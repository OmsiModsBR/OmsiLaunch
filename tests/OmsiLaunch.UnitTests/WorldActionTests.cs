using OmsiLaunch.Builds.Omsi23004;
using OmsiLaunch.Interop;

// The checks before calendar.set, player-vehicle.take-over and player-vehicle.move
// reach OMSI, over a fake memory laid out with the profile.
internal static class WorldActionTests
{
    private const uint Vehicle = 0x4000, Definition = 0x6000;

    public static async Task RunAsync()
    {
        var memory = new FakeMemory();
        var world = new OmsiWorldActions(memory, Omsi23004.Profile.Globals, Omsi23004.Profile.ObjectLayouts);
        var trip = Omsi23004.Profile.Globals["PlayerTripActive"];
        static Dictionary<string, string> Values(params (string Key, string Value)[] values) => values.ToDictionary(x => x.Key, x => x.Value);
        var now = new OmsiTimeSnapshot(8, 30, 12.5f, 10, 3, 2024);

        if (await world.PrepareCalendarAsync(Values(("date", "2024-02-29")), now) != new OmsiCalendarRequest(2024, 60, 8, 30, 12.5f)) throw new InvalidOperationException("The date alone did not keep the running clock.");
        if (await world.PrepareCalendarAsync(Values(("date", "2023-12-31"), ("hour", "23"), ("minute", "59"), ("second", "0")), now) != new OmsiCalendarRequest(2023, 365, 23, 59, 0f)) throw new InvalidOperationException("The date and time were not read.");
        await RefusedAsync(() => world.PrepareCalendarAsync(null, now), "OL_E_RUNTIME_ARGUMENT_REQUIRED");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2023-02-29")), now), "OL_E_RUNTIME_VALUE_INVALID");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-12-31")), now), "OL_E_RUNTIME_VALUE_INVALID");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-10"), ("hour", "24")), now), "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-10"), ("second", "NaN")), now), "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-10"), ("year", "2024")), now), "OL_E_RUNTIME_VALUE_INVALID");

        // A trip in progress: never back, and more than three hours ahead only when confirmed.
        memory.WriteByte(trip, 1);
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-10"), ("hour", "8"), ("minute", "0"), ("confirm", "true")), now), "OL_E_RUNTIME_TRIP_ACTIVE");
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-11")), now), "OL_E_RUNTIME_TRIP_ACTIVE");
        await world.PrepareCalendarAsync(Values(("date", "2024-03-11"), ("confirm", "true")), now);
        await world.PrepareCalendarAsync(Values(("date", "2024-03-10"), ("hour", "11")), now);
        memory.WriteByte(trip, 0);
        memory.WriteByte(Omsi23004.Profile.Globals["TimeHold"], 1);
        await RefusedAsync(() => world.PrepareCalendarAsync(Values(("date", "2024-03-11")), now), "OL_E_TIME_APPLY_FAILED");
        memory.WriteByte(Omsi23004.Profile.Globals["TimeHold"], 0);
        Console.WriteLine("PASS world-actions.calendar");

        uint F(string layout, string field) => Omsi23004.Profile.ObjectLayouts[layout][field];
        ValueTask<int> Drivable() => DrivableAsync(world);
        memory.WriteUInt32(Vehicle + F("RoadVehicleDefinition", "Definition"), Definition);
        memory.WriteByte(Vehicle + F("RoadVehicle", "OnMap"), 1);
        await RefusedAsync(Drivable, "OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE");
        memory.WriteUInt32(Definition + F("RoadVehicleDefinition", "TypeName"), 0x7000);
        await Drivable();
        memory.WriteByte(Vehicle + F("RoadVehicle", "MarkedForKilling"), 1);
        await RefusedAsync(Drivable, "OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE");
        memory.WriteByte(Vehicle + F("RoadVehicle", "MarkedForKilling"), 0);
        memory.WriteByte(Vehicle + F("RoadVehicle", "OnMap"), 0);
        await RefusedAsync(Drivable, "OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE");
        memory.WriteByte(Vehicle + F("RoadVehicle", "OnMap"), 1);
        memory.WriteByte(trip, 1);
        await RefusedAsync(Drivable, "OL_E_RUNTIME_TRIP_ACTIVE");
        Console.WriteLine("PASS world-actions.take-over");

        var target = Values(("entrypoint", "Depot"));
        await RefusedAsync(() => world.PrepareMoveAsync(target, Vehicle), "OL_E_RUNTIME_TRIP_ACTIVE");
        memory.WriteByte(trip, 0);
        if (await world.PrepareMoveAsync(target, Vehicle) != "Depot") throw new InvalidOperationException("The entrypoint was not accepted.");
        await RefusedAsync(() => world.PrepareMoveAsync(target, null), "OL_E_RUNTIME_PLAYER_VEHICLE_UNAVAILABLE");
        await RefusedAsync(() => world.PrepareMoveAsync(Values(("entrypoint", " ")), Vehicle), "OL_E_RUNTIME_ARGUMENT_REQUIRED");
        memory.WriteByte(Vehicle + F("RoadVehicle", "AiEnabled"), 1);
        await RefusedAsync(() => world.PrepareMoveAsync(target, Vehicle), "OL_E_RUNTIME_VEHICLE_NOT_DRIVABLE");
        Console.WriteLine("PASS world-actions.move");
    }

    private static async ValueTask<int> DrivableAsync(OmsiWorldActions world) { await world.RequireDrivableAsync(Vehicle); return 0; }

    private static async Task RefusedAsync<T>(Func<ValueTask<T>> action, string code)
    {
        try { await action(); }
        catch (Exception exception) when (exception.Message.Contains(code, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("Expected " + code + ".");
    }
}
