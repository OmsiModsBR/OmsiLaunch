using System.Text;
using OmsiLaunch.Builds.Omsi23004;
using OmsiLaunch.Interop;

// trip.read and trip.stops.list over a fake memory laid out with the profile.
internal static class TripReaderTests
{
    private const uint List = 0x1000, Wrapper = 0x2000, Vehicles = 0x3000, Vehicle = 0x4000, Manager = 0x20000, Lines = 0x21000, Tours = 0x22000,
        Entries = 0x23000, Trips = 0x24000, Stops = 0x25000, Profiles = 0x26000, Times = 0x27000, BusStops = 0x28000;
    private static uint nextText;

    public static async Task RunAsync()
    {
        nextText = 0x40000;
        var memory = new FakeMemory();
        var readers = new OmsiRuntimeReaders(memory, Omsi23004.Profile.Globals, Omsi23004.Profile.ObjectLayouts);
        uint F(string layout, string field) => Omsi23004.Profile.ObjectLayouts[layout][field];
        uint At(uint data, int index, string layout, string field) => data + (uint)index * F(layout, "Size") + F(layout, field);
        void Array(uint field, uint data, int count) { memory.WriteUInt32(field, data); memory.WriteInt32(data - 4, count); }
        void Schedule(string field, int value) => memory.WriteInt32(Vehicle + F("RoadVehicleSchedule", field), value);

        // No player vehicle.
        memory.WriteUInt32(Omsi23004.Profile.Globals["RoadVehicles"], List);
        memory.WriteUInt32(List + F("RoadVehicleList", "Items"), Wrapper);
        memory.WriteUInt32(Wrapper + 4, Vehicles); memory.WriteInt32(Wrapper + 8, 1); memory.WriteUInt32(Vehicles, Vehicle);
        memory.WriteInt32(Omsi23004.Profile.Globals["PlayerVehicleIndex"], -1);
        Expect(await readers.ReadTripAsync(), ("present", "false"), ("active", "false"));
        Expect(await readers.ListTripStopsAsync(), ("present", "false"), ("count", "0"), ("truncated", "false"));

        // A player vehicle, first without a timetable, then without an assignment.
        memory.WriteInt32(Omsi23004.Profile.Globals["PlayerVehicleIndex"], 0);
        Schedule("Line", -1);
        Expect(await readers.ReadTripAsync(), ("present", "true"), ("active", "false"));
        memory.WriteUInt32(Omsi23004.Profile.Globals["TimeTableManager"], Manager);
        Array(Manager + F("TimeTableManager", "Lines"), Lines, 2);
        Expect(await readers.ReadTripAsync(), ("present", "true"), ("active", "false"));

        // Line 1, tour 1, entry 1 -> trip 1, profile 1.
        Ansi(memory, At(Lines, 1, "TimeTableLine", "Name"), "76"); Array(At(Lines, 1, "TimeTableLine", "Tours"), Tours, 2);
        Ansi(memory, At(Tours, 1, "TimeTableTour", "Name"), "02"); Array(At(Tours, 1, "TimeTableTour", "Entries"), Entries, 3);
        memory.WriteSingle(At(Entries, 1, "TimeTableTourEntry", "StartTime"), 28800); memory.WriteSingle(At(Entries, 1, "TimeTableTourEntry", "EndTime"), 29400);
        memory.WriteSingle(At(Entries, 2, "TimeTableTourEntry", "StartTime"), 29700);
        Array(Manager + F("TimeTableManager", "Trips"), Trips, 2);
        Ansi(memory, At(Trips, 1, "TimeTableTrip", "Filename"), "76_BH-Kk"); Ansi(memory, At(Trips, 1, "TimeTableTrip", "Line"), "76"); Ansi(memory, At(Trips, 1, "TimeTableTrip", "Target"), "Krankenhaus");
        Array(At(Trips, 1, "TimeTableTrip", "BusStops"), Stops, 3); Array(At(Trips, 1, "TimeTableTrip", "Profiles"), Profiles, 2);
        Ansi(memory, At(Profiles, 1, "TimeTableProfile", "Name"), "standard"); Array(At(Profiles, 1, "TimeTableProfile", "StopTimes"), Times, 3);
        foreach (var (index, name, arrival, departure, stopping) in new[] { (0, "Bauernhof", 0f, 30f, 0), (1, "Praça São João", 120f, 135.5f, 2), (2, "Krankenhaus", 600f, 600f, 0) })
        {
            Unicode(memory, At(Stops, index, "TimeTableTripStop", "Name"), name);
            memory.WriteUInt32(At(Stops, index, "TimeTableTripStop", "FormalIdCode"), (uint)(100 + index));
            memory.WriteInt32(At(Stops, index, "TimeTableTripStop", "ListIndex"), -1);
            memory.WriteSingle(At(Times, index, "TimeTableStopTime", "Arrival"), arrival); memory.WriteSingle(At(Times, index, "TimeTableStopTime", "Departure"), departure);
            memory.WriteByte(At(Times, index, "TimeTableStopTime", "Stopping"), (byte)stopping);
        }
        memory.WriteUInt32(At(Stops, 2, "TimeTableTripStop", "IdCode"), 902);
        Schedule("Line", 1); Schedule("Tour", 1); Schedule("TourEntry", 1); Schedule("Trip", 1); Schedule("Profile", 1); Schedule("NextStop", 2); Schedule("PreviousStop", 0); Schedule("Delay", -45);
        memory.WriteUInt32(Vehicle + F("RoadVehicleSchedule", "NextStopId"), 902);
        memory.WriteSingle(Vehicle + F("RoadVehicleSchedule", "NextStopArrival"), 29400); memory.WriteSingle(Vehicle + F("RoadVehicleSchedule", "NextStopDeparture"), -1);
        memory.WriteSingle(Vehicle + F("RoadVehicleSchedule", "NextStopDistance"), 1_000_000);

        // An assignment OMSI does not consider valid carries no live values.
        var trip = await readers.ReadTripAsync();
        Expect(trip, ("active", "true"), ("valid", "false"), ("line", "76"), ("previous_stop_index", "0"));
        Absent(trip, "delay", "next_stop_index", "next_stop_name");

        memory.WriteByte(Vehicle + F("RoadVehicleSchedule", "Valid"), 1);
        trip = await readers.ReadTripAsync();
        Expect(trip, ("valid", "true"), ("handle", (await readers.ReadPlayerVehicleAsync())["handle"]), ("line_index", "1"), ("tour", "02"), ("tour_index", "1"), ("tour_entry_index", "1"), ("tour_entries", "3"),
            ("start_time", "28800"), ("end_time", "29400"), ("trip_index", "1"), ("trip", "76_BH-Kk"), ("trip_line", "76"), ("target", "Krankenhaus"), ("profile", "standard"), ("service_trip", "false"),
            ("stops", "3"), ("delay", "-45"), ("next_stop_index", "2"), ("next_stop_name", "Krankenhaus"), ("next_stop_id", "902"), ("next_stop_arrival", "29400"), ("next_stop_state", "approaching"));
        Absent(trip, "next_stop_distance", "next_stop_departure"); // stop not loaded, no departure time

        // The vehicle's own next-stop name (UTF-16) wins; distance and state are live.
        Unicode(memory, Vehicle + F("RoadVehicleSchedule", "NextStopName"), "Estação");
        memory.WriteSingle(Vehicle + F("RoadVehicleSchedule", "NextStopDistance"), 42.5f); memory.WriteByte(Vehicle + F("RoadVehicleSchedule", "NextStopState"), 2);
        Expect(await readers.ReadTripAsync(), ("next_stop_name", "Estação"), ("next_stop_distance", "42.5"), ("next_stop_state", "served"));

        // Stops: absolute times, the skipped stop, ids, pages.
        var stops = await readers.ListTripStopsAsync();
        Expect(stops, ("count", "3"), ("returned_count", "3"), ("truncated", "false"), ("tour_entry_index", "1"), ("next_stop_index", "2"),
            ("stop.0.name", "Bauernhof"), ("stop.0.id", "100"), ("stop.0.arrival", "28800"), ("stop.0.departure", "28830"), ("stop.0.served", "true"),
            ("stop.1.name", "Praça São João"), ("stop.1.departure", "28935.5"), ("stop.1.served", "false"), ("stop.2.id", "902"), ("stop.2.arrival", "29400"), ("stop.2.departure", "29400"));
        var first = await readers.ListTripStopsAsync(new ListPage(Limit: 2));
        Expect(first, ("returned_count", "2"), ("truncated", "true"), ("next_cursor", "i:2"));
        var second = await readers.ListTripStopsAsync(new ListPage(first["next_cursor"], 2));
        Expect(second, ("returned_count", "1"), ("truncated", "false"), ("stop.2.name", "Krankenhaus"));
        Absent(second, "stop.0.name", "next_cursor");
        Expect(await readers.ListTripStopsAsync(new ListPage("i:9")), ("count", "3"), ("returned_count", "0"), ("truncated", "false"));

        // Without a break the last departure is the next trip's start, wrapping after the last entry as OMSI does.
        memory.WriteByte(At(Entries, 1, "TimeTableTourEntry", "SmoothTransition"), 1);
        Expect(await readers.ListTripStopsAsync(), ("stop.1.departure", "28935.5"), ("stop.2.departure", "29700"));

        memory.WriteSingle(At(Entries, 0, "TimeTableTourEntry", "StartTime"), 25200); memory.WriteByte(At(Entries, 2, "TimeTableTourEntry", "SmoothTransition"), 1);
        Schedule("TourEntry", 2);
        Expect(await readers.ListTripStopsAsync(), ("stop.2.arrival", "30300"), ("stop.2.departure", "25200"));
        Schedule("TourEntry", 1);

        // A trip built from station links takes its stops from the bus stop list.
        memory.WriteInt32(At(Trips, 1, "TimeTableTrip", "TrackIndex"), -1);
        Array(Manager + F("TimeTableManager", "BusStops"), BusStops, 2);
        Unicode(memory, At(BusStops, 1, "TimeTableBusStop", "Name"), "Nordspitze"); Unicode(memory, At(BusStops, 1, "TimeTableBusStop", "Supplement"), "Bay 2");
        memory.WriteUInt32(At(BusStops, 1, "TimeTableBusStop", "IdCode"), 555); memory.WriteInt32(At(Stops, 0, "TimeTableTripStop", "ListIndex"), 1);
        memory.WriteInt32(At(Stops, 1, "TimeTableTripStop", "ListIndex"), 7); // outside the list: the trip's own record
        Expect(await readers.ListTripStopsAsync(), ("stop.0.name", "Nordspitze"), ("stop.0.supplement", "Bay 2"), ("stop.0.id", "555"), ("stop.1.name", "Praça São João"), ("stop.1.id", "101"));

        // A shorter profile leaves the remaining stops without times; no profile, all of them.
        memory.WriteInt32(Times - 4, 1);
        stops = await readers.ListTripStopsAsync();
        Expect(stops, ("stop.0.served", "true"), ("stop.2.name", "Krankenhaus")); Absent(stops, "stop.1.arrival", "stop.2.served");
        Schedule("Profile", 5);
        Absent(await readers.ReadTripAsync(), "profile", "profile_index"); Absent(await readers.ListTripStopsAsync(), "stop.0.arrival");

        // The end of the tour: OMSI leaves next stop -1 and an entry one past the last.
        Schedule("NextStop", -1);
        trip = await readers.ReadTripAsync();
        Expect(trip, ("active", "true"), ("delay", "-45")); Absent(trip, "next_stop_index", "next_stop_name", "next_stop_state");
        Schedule("TourEntry", 3);
        Expect(await readers.ReadTripAsync(), ("present", "true"), ("active", "false"));
        Schedule("TourEntry", 1); Schedule("Trip", 2);
        Expect(await readers.ListTripStopsAsync(), ("active", "false"), ("count", "0"));
        Console.WriteLine("PASS interop.trip-read");
    }

    private static void Ansi(FakeMemory memory, uint field, string value) => WriteText(memory, field, value.Length, Encoding.ASCII.GetBytes(value));
    private static void Unicode(FakeMemory memory, uint field, string value) => WriteText(memory, field, value.Length, Encoding.Unicode.GetBytes(value));
    private static void WriteText(FakeMemory memory, uint field, int length, byte[] data)
    {
        var address = nextText; nextText += 0x100;
        memory.WriteUInt32(field, address); memory.WriteInt32(address - 4, length);
        for (var index = 0; index < data.Length; index++) memory.WriteByte(address + (uint)index, data[index]);
    }

    private static void Expect(IReadOnlyDictionary<string, string> values, params (string Key, string Value)[] expected)
    {
        foreach (var (key, value) in expected)
            if (!values.TryGetValue(key, out var actual) || actual != value) throw new InvalidOperationException($"Trip reader: {key} is '{actual ?? "absent"}', expected '{value}'.");
    }

    private static void Absent(IReadOnlyDictionary<string, string> values, params string[] keys)
    {
        foreach (var key in keys) if (values.ContainsKey(key)) throw new InvalidOperationException($"Trip reader: {key} must be absent, is '{values[key]}'.");
    }
}
