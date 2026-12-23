using OmsiLaunch.Builds.Omsi23004;
using OmsiLaunch.Interop;

// camera.driver.read and camera.driver.set over a fake memory laid out with the profile.
internal static class DriverCameraTests
{
    private const uint List = 0x1000, Wrapper = 0x2000, Vehicles = 0x3000, Vehicle = 0x4000, Presets = 0x20004, First = 0x21000, Second = 0x22000;

    public static async Task RunAsync()
    {
        var memory = new FakeMemory();
        var camera = new OmsiDriverCamera(memory, Omsi23004.Profile.Globals, Omsi23004.Profile.ObjectLayouts);
        uint F(string layout, string field) => Omsi23004.Profile.ObjectLayouts[layout][field];
        static Dictionary<string, string> Values(params (string Key, string Value)[] values) => values.ToDictionary(x => x.Key, x => x.Value);

        memory.WriteUInt32(Omsi23004.Profile.Globals["RoadVehicles"], List);
        memory.WriteUInt32(List + F("RoadVehicleList", "Items"), Wrapper);
        memory.WriteUInt32(Wrapper + 4, Vehicles); memory.WriteInt32(Wrapper + 8, 1); memory.WriteUInt32(Vehicles, Vehicle);
        memory.WriteInt32(Omsi23004.Profile.Globals["PlayerVehicleIndex"], -1);
        await RefusedAsync(() => camera.ReadAsync(null), "OL_E_RUNTIME_PLAYER_VEHICLE_UNAVAILABLE");
        memory.WriteInt32(Omsi23004.Profile.Globals["PlayerVehicleIndex"], 0);
        await RefusedAsync(() => camera.ReadAsync(null), "OL_E_RUNTIME_DRIVER_CAMERA_UNAVAILABLE");

        memory.WriteUInt32(Vehicle + F("RoadVehicle", "DriverCameras"), Presets); memory.WriteInt32(Presets - 4, 2);
        memory.WriteUInt32(Presets, First); memory.WriteUInt32(Presets + 4, Second);
        memory.WriteInt32(Vehicle + F("RoadVehicle", "ActiveDriverCamera"), 1);
        memory.WriteInt32(Omsi23004.Profile.Globals["ActiveCameraFamily"], 0);
        memory.WriteSingle(Second + F("Camera", "Heading"), 5f); memory.WriteSingle(Second + F("Camera", "NormalHeading"), 5f); memory.WriteSingle(First + F("Camera", "Heading"), 7f);

        var read = await camera.ReadAsync(null);
        if (read["preset"] != "1" || read["active_preset"] != "1" || read["preset_count"] != "2" || read["in_view"] != "true" || read["heading"] != "5") throw new InvalidOperationException("The active driver preset was not read.");
        read = await camera.ReadAsync(Values(("preset", "0")));
        if (read["preset"] != "0" || read["in_view"] != "false" || read["heading"] != "7") throw new InvalidOperationException("The requested driver preset was not read.");

        var written = await camera.WriteAsync(Values(("heading", "-12.5"), ("position_z", "1.75")));
        if (written["heading"] != "-12.5" || written["position_z"] != "1.75" || written["normal_heading"] != "5") throw new InvalidOperationException("The driver preset was not written, or its normal values changed.");
        if ((await camera.ReadAsync(Values(("preset", "0"))))["heading"] != "7") throw new InvalidOperationException("Writing one preset changed another.");

        // A rejected request writes nothing, whatever the order of its values.
        await RefusedAsync(() => camera.WriteAsync(Values(("heading", "20"), ("field_of_view", "500"))), "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        await RefusedAsync(() => camera.WriteAsync(Values(("heading", "NaN"))), "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        await RefusedAsync(() => camera.WriteAsync(Values(("normal_heading", "1"))), "OL_E_RUNTIME_VALUE_INVALID");
        await RefusedAsync(() => camera.WriteAsync(Values(("preset", "0"))), "OL_E_RUNTIME_ARGUMENT_REQUIRED");
        await RefusedAsync(() => camera.ReadAsync(Values(("preset", "2"))), "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
        if ((await camera.ReadAsync(null))["heading"] != "-12.5") throw new InvalidOperationException("A rejected request changed the driver preset.");

        // Another camera family is on screen: the preset is still readable and writable.
        memory.WriteInt32(Omsi23004.Profile.Globals["ActiveCameraFamily"], 2);
        if ((await camera.ReadAsync(null))["in_view"] != "false") throw new InvalidOperationException("The driver preset was reported in view under another camera.");
        Console.WriteLine("PASS driver-camera.read-write");
    }

    private static async Task RefusedAsync(Func<ValueTask<IReadOnlyDictionary<string, string>>> action, string code)
    {
        try { await action(); }
        catch (Exception exception) when (exception.Message.Contains(code, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("Expected " + code + ".");
    }
}
