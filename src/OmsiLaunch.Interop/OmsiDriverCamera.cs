using System.Globalization;

namespace OmsiLaunch.Interop;

// The driver's camera presets of the player vehicle. OMSI copies the active
// preset into the driver view every frame, so a value written here persists,
// while one written to the live camera is overwritten by the next frame. OMSI's
// own mouse look and zoom write the same fields; its reset-view command returns
// to the preset's normal values, which are only read here.
public sealed class OmsiDriverCamera
{
    private const int MaximumPresets = 256;
    private const float MaximumOffset = 100f;
    // Argument, layout field, byte offset inside it, accepted range.
    private static readonly (string Name, string Field, uint Offset, float Minimum, float Maximum)[] Writable =
    {
        ("heading", "Heading", 0, -360f, 360f),
        ("pitch", "Pitch", 0, -90f, 90f),
        ("field_of_view", "FieldOfView", 0, 10f, 170f),
        ("position_x", "Position", 0, -MaximumOffset, MaximumOffset),
        ("position_y", "Position", 4, -MaximumOffset, MaximumOffset),
        ("position_z", "Position", 8, -MaximumOffset, MaximumOffset),
    };
    private static readonly (string Name, string Field, uint Offset)[] ReadOnly =
    {
        ("distance", "Distance", 0), ("normal_heading", "NormalHeading", 0), ("normal_pitch", "NormalPitch", 0), ("normal_field_of_view", "NormalFieldOfView", 0),
        ("normal_position_x", "NormalPosition", 0), ("normal_position_y", "NormalPosition", 4), ("normal_position_z", "NormalPosition", 8),
    };

    private readonly IOmsiMemory memory;
    private readonly IReadOnlyDictionary<string, uint> globals;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, uint>> layouts;

    public OmsiDriverCamera(IOmsiMemory memory, IReadOnlyDictionary<string, uint> globals, IReadOnlyDictionary<string, IReadOnlyDictionary<string, uint>> layouts)
    {
        this.memory = memory; this.globals = globals; this.layouts = layouts;
    }

    public async ValueTask<IReadOnlyDictionary<string, string>> ReadAsync(IReadOnlyDictionary<string, string>? arguments, CancellationToken cancellationToken = default)
    {
        if (arguments is not null && arguments.Keys.FirstOrDefault(x => x != "preset") is { } unknown) throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: unknown argument " + unknown + ".", nameof(arguments));
        return await DescribeAsync(await ResolveAsync(arguments, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    // Every value is checked before the first write, so a rejected request
    // changes nothing.
    public async ValueTask<IReadOnlyDictionary<string, string>> WriteAsync(IReadOnlyDictionary<string, string>? arguments, CancellationToken cancellationToken = default)
    {
        var writes = new List<(string Field, uint Offset, float Value)>();
        foreach (var (name, text) in arguments ?? new Dictionary<string, string>())
        {
            if (name == "preset") continue;
            var target = Array.Find(Writable, x => x.Name == name);
            if (target.Name is null) throw new ArgumentException("OL_E_RUNTIME_VALUE_INVALID: unknown argument " + name + ".", nameof(arguments));
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !float.IsFinite(value) || value < target.Minimum || value > target.Maximum)
                throw new ArgumentOutOfRangeException(name, "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
            writes.Add((target.Field, target.Offset, value));
        }
        if (writes.Count == 0) throw new InvalidOperationException("OL_E_RUNTIME_ARGUMENT_REQUIRED");
        var camera = await ResolveAsync(arguments, cancellationToken).ConfigureAwait(false);
        var layout = Layout("Camera");
        foreach (var write in writes) await memory.WriteValueAsync(camera.Address + layout[write.Field] + write.Offset, write.Value, cancellationToken).ConfigureAwait(false);
        return await DescribeAsync(camera, cancellationToken).ConfigureAwait(false);
    }

    private sealed record Preset(uint Address, int Index, int Active, int Count);

    private async ValueTask<Preset> ResolveAsync(IReadOnlyDictionary<string, string>? arguments, CancellationToken cancellationToken)
    {
        int? requested = null;
        if (arguments is not null && arguments.TryGetValue("preset", out var text))
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) throw new ArgumentOutOfRangeException("preset", "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
            requested = parsed;
        }
        var player = await PlayerVehicleAsync(cancellationToken).ConfigureAwait(false);
        var vehicle = Layout("RoadVehicle");
        var presets = await memory.ReadPointer32Async(player + vehicle["DriverCameras"], cancellationToken).ConfigureAwait(false);
        // A Delphi dynamic array: its length precedes the first element.
        var count = presets == 0 ? 0 : await memory.ReadValueAsync<int>(presets - 4, cancellationToken).ConfigureAwait(false);
        if (count is <= 0 or > MaximumPresets) throw new InvalidOperationException("OL_E_RUNTIME_DRIVER_CAMERA_UNAVAILABLE");
        var active = await memory.ReadValueAsync<int>(player + vehicle["ActiveDriverCamera"], cancellationToken).ConfigureAwait(false);
        var index = requested ?? active;
        if (index < 0 || index >= count)
        {
            if (requested is not null) throw new ArgumentOutOfRangeException("preset", "OL_E_RUNTIME_VALUE_OUT_OF_RANGE");
            throw new InvalidOperationException("OL_E_RUNTIME_DRIVER_CAMERA_UNAVAILABLE");
        }
        var camera = await memory.ReadPointer32Async(presets + checked((uint)index * 4), cancellationToken).ConfigureAwait(false);
        if (camera == 0) throw new InvalidOperationException("OL_E_RUNTIME_DRIVER_CAMERA_UNAVAILABLE");
        return new(camera, index, active, count);
    }

    private async ValueTask<uint> PlayerVehicleAsync(CancellationToken cancellationToken)
    {
        var index = await memory.ReadValueAsync<int>(globals["PlayerVehicleIndex"], cancellationToken).ConfigureAwait(false);
        var list = await memory.ReadPointer32Async(globals["RoadVehicles"], cancellationToken).ConfigureAwait(false);
        var items = list == 0 ? 0 : await memory.ReadPointer32Async(list + Layout("RoadVehicleList")["Items"], cancellationToken).ConfigureAwait(false);
        if (items != 0)
        {
            var data = await memory.ReadPointer32Async(items + 4, cancellationToken).ConfigureAwait(false);
            var count = await memory.ReadValueAsync<int>(items + 8, cancellationToken).ConfigureAwait(false);
            if (data != 0 && index >= 0 && index < count)
            {
                var player = await memory.ReadPointer32Async(data + checked((uint)index * 4), cancellationToken).ConfigureAwait(false);
                if (player != 0) return player;
            }
        }
        throw new InvalidOperationException("OL_E_RUNTIME_PLAYER_VEHICLE_UNAVAILABLE");
    }

    private async ValueTask<IReadOnlyDictionary<string, string>> DescribeAsync(Preset preset, CancellationToken cancellationToken)
    {
        var layout = Layout("Camera");
        var family = await memory.ReadValueAsync<int>(globals["ActiveCameraFamily"], cancellationToken).ConfigureAwait(false);
        var output = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["preset"] = Text(preset.Index), ["active_preset"] = Text(preset.Active), ["preset_count"] = Text(preset.Count),
            // True when the driver view is drawn from this preset now.
            ["in_view"] = family == 0 && preset.Index == preset.Active ? "true" : "false",
        };
        foreach (var field in Writable.Select(x => (x.Name, x.Field, x.Offset)).Concat(ReadOnly))
            output[field.Name] = (await memory.ReadValueAsync<float>(preset.Address + layout[field.Field] + field.Offset, cancellationToken).ConfigureAwait(false)).ToString(CultureInfo.InvariantCulture);
        return output;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    private IReadOnlyDictionary<string, uint> Layout(string name) => layouts.TryGetValue(name, out var layout) ? layout : throw new InvalidOperationException("Missing profiled layout: " + name);
}
