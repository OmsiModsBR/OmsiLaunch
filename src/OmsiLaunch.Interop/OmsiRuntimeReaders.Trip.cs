using System.Globalization;

namespace OmsiLaunch.Interop;

// The player vehicle's timetable trip. OMSI keeps the assignment on the vehicle
// as indices into the timetable manager's arrays; every index is checked against
// the live array before it is followed, because OMSI leaves indices of an ended
// tour behind (the tour entry one past the last, the next stop at -1).
public sealed partial class OmsiRuntimeReaders
{
    // OMSI resets the distance to 1,000,000 while the stop's object is not loaded
    // and may then still add the vehicle's own length to it.
    private const float StopDistanceUnknown = 900_000f;

    private readonly record struct TripContext(string Handle, uint Vehicle, bool Valid, int LineIndex, uint Line, int TourIndex, uint Tour,
        int EntryIndex, uint Entry, uint Entries, int EntryCount, int TripIndex, uint Trip, uint Stops, int StopCount, int ProfileIndex, uint Profile, int NextStop, int PreviousStop);

    public async ValueTask<IReadOnlyDictionary<string, string>> ReadTripAsync(CancellationToken cancellationToken = default)
    {
        var (present, context) = await PlayerTripAsync(cancellationToken).ConfigureAwait(false);
        var output = new Dictionary<string, string>(StringComparer.Ordinal) { ["present"] = Flag(present), ["active"] = Flag(context is not null) };
        if (context is not { } trip) return output;

        var schedule = Layout("RoadVehicleSchedule"); var lineLayout = Layout("TimeTableLine"); var tourLayout = Layout("TimeTableTour");
        var entryLayout = Layout("TimeTableTourEntry"); var tripLayout = Layout("TimeTableTrip"); var profileLayout = Layout("TimeTableProfile");
        output["handle"] = trip.Handle;
        output["valid"] = Flag(trip.Valid);
        output["line_index"] = Text(trip.LineIndex);
        output["line"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Line + lineLayout["Name"], cancellationToken)).ConfigureAwait(false);
        output["tour_index"] = Text(trip.TourIndex);
        output["tour"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Tour + tourLayout["Name"], cancellationToken)).ConfigureAwait(false);
        output["tour_entry_index"] = Text(trip.EntryIndex);
        output["tour_entries"] = Text(trip.EntryCount);
        output["start_time"] = await FloatAsync(trip.Entry, entryLayout, "StartTime", cancellationToken).ConfigureAwait(false);
        output["end_time"] = await FloatAsync(trip.Entry, entryLayout, "EndTime", cancellationToken).ConfigureAwait(false);
        output["trip_index"] = Text(trip.TripIndex);
        output["trip"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Trip + tripLayout["Filename"], cancellationToken)).ConfigureAwait(false);
        output["trip_line"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Trip + tripLayout["Line"], cancellationToken)).ConfigureAwait(false);
        output["target"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Trip + tripLayout["Target"], cancellationToken)).ConfigureAwait(false);
        if (trip.Profile != 0)
        {
            output["profile_index"] = Text(trip.ProfileIndex);
            output["profile"] = await SafeStringAsync(() => ReadAnsiAsync(trip.Profile + profileLayout["Name"], cancellationToken)).ConfigureAwait(false);
            output["service_trip"] = Flag(await memory.ReadValueAsync<byte>(trip.Profile + profileLayout["ServiceTrip"], cancellationToken).ConfigureAwait(false) != 0);
        }
        output["stops"] = Text(trip.StopCount);
        if (trip.PreviousStop >= 0 && trip.PreviousStop < trip.StopCount) output["previous_stop_index"] = Text(trip.PreviousStop);
        // OMSI computes the values below only while it considers the assignment valid.
        if (!trip.Valid) return output;
        output["delay"] = await IntAsync(trip.Vehicle, schedule, "Delay", cancellationToken).ConfigureAwait(false);
        if (trip.NextStop < 0 || trip.NextStop >= trip.StopCount) return output;

        output["next_stop_index"] = Text(trip.NextStop);
        var name = await SafeStringAsync(() => ReadUnicodeAsync(trip.Vehicle + schedule["NextStopName"], cancellationToken)).ConfigureAwait(false);
        output["next_stop_name"] = name.Length != 0 ? name : (await StopIdentityAsync(trip, trip.NextStop, cancellationToken).ConfigureAwait(false)).Name;
        output["next_stop_id"] = (await memory.ReadValueAsync<uint>(trip.Vehicle + schedule["NextStopId"], cancellationToken).ConfigureAwait(false)).ToString(CultureInfo.InvariantCulture);
        var arrival = await memory.ReadValueAsync<float>(trip.Vehicle + schedule["NextStopArrival"], cancellationToken).ConfigureAwait(false);
        var departure = await memory.ReadValueAsync<float>(trip.Vehicle + schedule["NextStopDeparture"], cancellationToken).ConfigureAwait(false);
        if (arrival >= 0) output["next_stop_arrival"] = Text(arrival); // -1: OMSI has no time for the stop
        if (departure >= 0) output["next_stop_departure"] = Text(departure);
        var distance = await memory.ReadValueAsync<float>(trip.Vehicle + schedule["NextStopDistance"], cancellationToken).ConfigureAwait(false);
        if (float.IsFinite(distance) && distance < StopDistanceUnknown) output["next_stop_distance"] = Text(distance);
        var state = await memory.ReadValueAsync<byte>(trip.Vehicle + schedule["NextStopState"], cancellationToken).ConfigureAwait(false);
        output["next_stop_state"] = state switch { 0 => "approaching", 1 => "at-stop", 2 => "served", _ => "unknown" };
        return output;
    }

    public async ValueTask<IReadOnlyDictionary<string, string>> ListTripStopsAsync(ListPage? page = null, CancellationToken cancellationToken = default)
    {
        page ??= ListPage.First;
        var start = page.StartIndex();
        var (present, context) = await PlayerTripAsync(cancellationToken).ConfigureAwait(false);
        var output = new Dictionary<string, string>(StringComparer.Ordinal) { ["present"] = Flag(present), ["active"] = Flag(context is not null) };
        if (context is not { } trip) { ListPage.CompleteIndex(output, 0, 0, 0); return output; }

        // The trip can change between two pages: these three tell the caller.
        output["line_index"] = Text(trip.LineIndex); output["tour_index"] = Text(trip.TourIndex); output["tour_entry_index"] = Text(trip.EntryIndex);
        if (trip.Valid && trip.NextStop >= 0 && trip.NextStop < trip.StopCount) output["next_stop_index"] = Text(trip.NextStop);
        var end = (int)Math.Min(trip.StopCount, (long)start + page.Take(128));
        ListPage.CompleteIndex(output, trip.StopCount, Math.Min(start, trip.StopCount), Math.Max(0, end - start));

        var entryLayout = Layout("TimeTableTourEntry"); var profileLayout = Layout("TimeTableProfile"); var timeLayout = Layout("TimeTableStopTime");
        var times = trip.Profile == 0 ? 0 : await memory.ReadPointer32Async(trip.Profile + profileLayout["StopTimes"], cancellationToken).ConfigureAwait(false);
        var timeCount = await ReadArrayLengthAsync(times, cancellationToken).ConfigureAwait(false);
        var startTime = await memory.ReadValueAsync<float>(trip.Entry + entryLayout["StartTime"], cancellationToken).ConfigureAwait(false);
        for (var index = start; index < end; index++)
        {
            var prefix = $"stop.{index}.";
            var stop = await StopIdentityAsync(trip, index, cancellationToken).ConfigureAwait(false);
            output[prefix + "name"] = stop.Name; output[prefix + "supplement"] = stop.Supplement; output[prefix + "id"] = stop.Id.ToString(CultureInfo.InvariantCulture);
            if (index >= timeCount) continue;
            var time = checked(times + (uint)index * timeLayout["Size"]);
            var departure = startTime + await memory.ReadValueAsync<float>(time + timeLayout["Departure"], cancellationToken).ConfigureAwait(false);
            // A vehicle that continues without a break leaves the last stop when its next trip starts.
            if (index == trip.StopCount - 1 && await memory.ReadValueAsync<byte>(trip.Entry + entryLayout["SmoothTransition"], cancellationToken).ConfigureAwait(false) != 0)
            {
                var next = trip.EntryIndex + 1 < trip.EntryCount ? trip.EntryIndex + 1 : 0;
                departure = await memory.ReadValueAsync<float>(checked(trip.Entries + (uint)next * entryLayout["Size"]) + entryLayout["StartTime"], cancellationToken).ConfigureAwait(false);
            }
            output[prefix + "arrival"] = Text(startTime + await memory.ReadValueAsync<float>(time + timeLayout["Arrival"], cancellationToken).ConfigureAwait(false));
            output[prefix + "departure"] = Text(departure);
            output[prefix + "served"] = Flag(await memory.ReadValueAsync<byte>(time + timeLayout["Stopping"], cancellationToken).ConfigureAwait(false) != 2);
        }
        return output;
    }

    // Present: OMSI has a player vehicle. Context: null without a timetable trip.
    private async ValueTask<(bool Present, TripContext? Context)> PlayerTripAsync(CancellationToken token)
    {
        var playerIndex = await memory.ReadValueAsync<int>(globals["PlayerVehicleIndex"], token).ConfigureAwait(false);
        var addresses = await RoadVehicleAddressesAsync(token).ConfigureAwait(false);
        if (playerIndex < 0 || playerIndex >= addresses.Length || addresses[playerIndex] == 0) return (false, null);
        var vehicle = addresses[playerIndex];
        var schedule = Layout("RoadVehicleSchedule");
        async ValueTask<int> Index(string field) => await memory.ReadValueAsync<int>(vehicle + schedule[field], token).ConfigureAwait(false);

        var manager = await memory.ReadPointer32Async(globals["TimeTableManager"], token).ConfigureAwait(false);
        if (manager == 0) return (true, null); // no map timetable loaded
        var managerLayout = Layout("TimeTableManager");
        var lineIndex = await Index("Line").ConfigureAwait(false);
        var (line, _, _) = await RecordAsync(manager + managerLayout["Lines"], lineIndex, "TimeTableLine", token).ConfigureAwait(false);
        if (line == 0) return (true, null);
        var tourIndex = await Index("Tour").ConfigureAwait(false);
        var (tour, _, _) = await RecordAsync(line + Layout("TimeTableLine")["Tours"], tourIndex, "TimeTableTour", token).ConfigureAwait(false);
        if (tour == 0) return (true, null);
        var entryIndex = await Index("TourEntry").ConfigureAwait(false);
        var (entry, entries, entryCount) = await RecordAsync(tour + Layout("TimeTableTour")["Entries"], entryIndex, "TimeTableTourEntry", token).ConfigureAwait(false);
        if (entry == 0) return (true, null);
        var tripIndex = await Index("Trip").ConfigureAwait(false);
        var (trip, _, _) = await RecordAsync(manager + managerLayout["Trips"], tripIndex, "TimeTableTrip", token).ConfigureAwait(false);
        if (trip == 0) return (true, null);
        var tripLayout = Layout("TimeTableTrip");
        var profileIndex = await Index("Profile").ConfigureAwait(false);
        var (profile, _, _) = await RecordAsync(trip + tripLayout["Profiles"], profileIndex, "TimeTableProfile", token).ConfigureAwait(false);
        var stops = await memory.ReadPointer32Async(trip + tripLayout["BusStops"], token).ConfigureAwait(false);
        return (true, new TripContext(await GetRoadVehicleHandleAsync(vehicle, token).ConfigureAwait(false), vehicle,
            await memory.ReadValueAsync<byte>(vehicle + schedule["Valid"], token).ConfigureAwait(false) != 0,
            lineIndex, line, tourIndex, tour, entryIndex, entry, entries, entryCount, tripIndex, trip,
            stops, await ReadArrayLengthAsync(stops, token).ConfigureAwait(false), profileIndex, profile,
            await Index("NextStop").ConfigureAwait(false), await Index("PreviousStop").ConfigureAwait(false)));
    }

    // A record of a dynamic array by index; address 0 when the index is outside it.
    private async ValueTask<(uint Address, uint Data, int Count)> RecordAsync(uint arrayField, int index, string layout, CancellationToken token)
    {
        var data = await memory.ReadPointer32Async(arrayField, token).ConfigureAwait(false);
        var count = await ReadArrayLengthAsync(data, token).ConfigureAwait(false);
        return (index >= 0 && index < count ? checked(data + (uint)index * Layout(layout)["Size"]) : 0, data, count);
    }

    // As OMSI does: a trip built from station links names its stops through the
    // manager's bus stop list, any other trip through its own records.
    private async ValueTask<(string Name, string Supplement, uint Id)> StopIdentityAsync(TripContext trip, int index, CancellationToken token)
    {
        var layout = Layout("TimeTableTripStop"); var stop = checked(trip.Stops + (uint)index * layout["Size"]);
        if (await memory.ReadValueAsync<int>(trip.Trip + Layout("TimeTableTrip")["TrackIndex"], token).ConfigureAwait(false) < 0)
        {
            var manager = await ObjectAddressAsync("TimeTableManager", token).ConfigureAwait(false);
            var listIndex = await memory.ReadValueAsync<int>(stop + layout["ListIndex"], token).ConfigureAwait(false);
            var (listed, _, _) = await RecordAsync(manager + Layout("TimeTableManager")["BusStops"], listIndex, "TimeTableBusStop", token).ConfigureAwait(false);
            if (listed != 0)
            {
                var list = Layout("TimeTableBusStop");
                return (await SafeStringAsync(() => ReadUnicodeAsync(listed + list["Name"], token)).ConfigureAwait(false),
                    await SafeStringAsync(() => ReadUnicodeAsync(listed + list["Supplement"], token)).ConfigureAwait(false),
                    await memory.ReadValueAsync<uint>(listed + list["IdCode"], token).ConfigureAwait(false));
            }
        }
        var id = await memory.ReadValueAsync<uint>(stop + layout["IdCode"], token).ConfigureAwait(false);
        if (id == 0) id = await memory.ReadValueAsync<uint>(stop + layout["FormalIdCode"], token).ConfigureAwait(false);
        return (await SafeStringAsync(() => ReadUnicodeAsync(stop + layout["Name"], token)).ConfigureAwait(false),
            await SafeStringAsync(() => ReadUnicodeAsync(stop + layout["Supplement"], token)).ConfigureAwait(false), id);
    }

    private static string Flag(bool value) => value ? "true" : "false";
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text(float value) => value.ToString(CultureInfo.InvariantCulture);
}
