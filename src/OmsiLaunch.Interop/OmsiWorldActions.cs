using System.Globalization;

namespace OmsiLaunch.Interop;

public sealed record OmsiCalendarRequest(int Year, int DayOfYear, int Hour, int Minute, float Second);

// What a request to change the date, the player's vehicle or its position must
// satisfy before OMSI's own routine runs. OMSI's dialogs make the same checks:
// they offer only drivable vehicles, and keep the player's vehicle, its position
// and the past out of reach while a timetable trip is in progress.
public sealed class OmsiWorldActions
{
    // OMSI's date dialog asks before it skips more than this during a trip.
    private static readonly TimeSpan TripSkip = TimeSpan.FromHours(3);
    private static readonly string[] CalendarArguments = { "date", "hour", "minute", "second", "confirm" };

    private readonly IOmsiMemory memory;
    private readonly IReadOnlyDictionary<string, uint> globals;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, uint>> layouts;

    public OmsiWorldActions(IOmsiMemory memory, IReadOnlyDictionary<string, uint> globals, IReadOnlyDictionary<string, IReadOnlyDictionary<string, uint>> layouts)
    {
        this.memory = memory; this.globals = globals; this.layouts = layouts;
    }

    // A time field left out keeps the running clock's value.
    public async ValueTask<OmsiCalendarRequest> PrepareCalendarAsync(IReadOnlyDictionary<string, string>? arguments, OmsiTimeSnapshot now, CancellationToken cancellationToken = default)
    {
        if (arguments is null || !arguments.TryGetValue("date", out var text)) throw new InvalidOperationException("OL_E_RUNTIME_ARGUMENT_REQUIRED: date");
        if (arguments.Keys.FirstOrDefault(name => !CalendarArguments.Contains(name)) is { } unknown) throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: unknown argument " + unknown + ".", nameof(arguments));
        if (!DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: date must be a valid yyyy-MM-dd date.", nameof(arguments));
        // OMSI's calendar wraps day 366 to 1 January.
        if (date.DayOfYear == 366) throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: OMSI's calendar cannot represent 31 December of a leap year.", nameof(arguments));
        var hour = Whole(arguments, "hour", 23) ?? now.Hour;
        var minute = Whole(arguments, "minute", 59) ?? now.Minute;
        var second = now.Second is >= 0f and < 60f ? now.Second : 0f;
        if (arguments.TryGetValue("second", out var secondText) &&
            (!float.TryParse(secondText, NumberStyles.Float, CultureInfo.InvariantCulture, out second) || !(second is >= 0f and < 60f)))
            throw new ArgumentOutOfRangeException("second", "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        var confirmed = false;
        if (arguments.TryGetValue("confirm", out var confirmText) && !bool.TryParse(confirmText, out confirmed))
            throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: confirm must be true or false.", nameof(arguments));

        if (await FlagAsync("TimeHold", cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("OL_E_TIME_APPLY_FAILED: OMSI holds its clock now.");
        if (await FlagAsync("PlayerTripActive", cancellationToken).ConfigureAwait(false))
        {
            var target = date.AddHours(hour).AddMinutes(minute).AddSeconds(second);
            var current = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddSeconds(now.Second);
            if (target < current) throw new InvalidOperationException("OL_E_RUNTIME_TRIP_ACTIVE: OMSI does not go back in time during a timetable trip.");
            if (target - current > TripSkip && !confirmed) throw new InvalidOperationException("OL_E_RUNTIME_TRIP_ACTIVE: this skips more than three hours of the timetable trip in progress; send confirm=true to do it.");
        }
        return new(date.Year, date.DayOfYear, hour, minute, second);
    }

    // OMSI's "search for bus" list: vehicles with a type name that are on the map.
    public async ValueTask RequireDrivableAsync(uint vehicle, CancellationToken cancellationToken = default)
    {
        await RequireNoTripAsync(cancellationToken).ConfigureAwait(false);
        var layout = Layout("RoadVehicle");
        var definition = await memory.ReadPointer32Async(vehicle + Layout("RoadVehicleDefinition")["Definition"], cancellationToken).ConfigureAwait(false);
        if (definition == 0 || await memory.ReadPointer32Async(definition + Layout("RoadVehicleDefinition")["TypeName"], cancellationToken).ConfigureAwait(false) == 0)
            throw new InvalidOperationException("OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE: OMSI does not offer this vehicle to the player.");
        if (await memory.ReadValueAsync<byte>(vehicle + layout["OnMap"], cancellationToken).ConfigureAwait(false) == 0 ||
            await memory.ReadValueAsync<byte>(vehicle + layout["MarkedForKilling"], cancellationToken).ConfigureAwait(false) != 0)
            throw new InvalidOperationException("OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE: the vehicle is not on a loaded part of the map.");
    }

    // The player's own vehicle, driven by the player: OMSI steers one under AI control along its path.
    public async ValueTask<string> PrepareMoveAsync(IReadOnlyDictionary<string, string>? arguments, uint? player, CancellationToken cancellationToken = default)
    {
        if (arguments is null || arguments.Count != 1 || !arguments.TryGetValue("entrypoint", out var entrypoint) || string.IsNullOrWhiteSpace(entrypoint)) throw new InvalidOperationException("OL_E_RUNTIME_ARGUMENT_REQUIRED: entrypoint");
        if (entrypoint.Length > 255 || entrypoint.Any(char.IsControl)) throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID", nameof(arguments));
        if (player is not { } vehicle) throw new InvalidOperationException("OL_E_RUNTIME_PLAYER_VEHICLE_UNAVAILABLE");
        await RequireNoTripAsync(cancellationToken).ConfigureAwait(false);
        if (await memory.ReadValueAsync<byte>(vehicle + Layout("RoadVehicle")["AiEnabled"], cancellationToken).ConfigureAwait(false) != 0)
            throw new InvalidOperationException("OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE: the player's vehicle is under AI control.");
        return entrypoint;
    }

    private async ValueTask RequireNoTripAsync(CancellationToken cancellationToken)
    {
        if (await FlagAsync("PlayerTripActive", cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("OL_E_RUNTIME_TRIP_ACTIVE: the player drives a timetable trip; end it in OMSI first.");
    }

    private async ValueTask<bool> FlagAsync(string name, CancellationToken cancellationToken) =>
        await memory.ReadValueAsync<byte>(globals[name], cancellationToken).ConfigureAwait(false) != 0;

    private static int? Whole(IReadOnlyDictionary<string, string> arguments, string name, int maximum)
    {
        if (!arguments.TryGetValue(name, out var text)) return null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > maximum) throw new ArgumentOutOfRangeException(name, "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        return value;
    }

    private IReadOnlyDictionary<string, uint> Layout(string name) => layouts.TryGetValue(name, out var layout) ? layout : throw new InvalidOperationException("Missing profiled layout: " + name);
}
