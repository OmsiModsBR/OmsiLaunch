using System.Text;
using OmsiLaunch.Api;
using OmsiLaunch.Content;
using OmsiLaunch.Core;

// PLAYER VEHICLE: installed identities become the names OMSI compares; only a
// NEW_MAP session creates the vehicle.
internal static class PlayerVehicleTests
{
    private const string Bus = @"Vehicles\Citaro\Citaro.bus", Paint = @"Vehicles\Citaro\Texture\Werbung.cti#item:2", Hof = @"Vehicles\Citaro\Grundorf.hof";

    public static void Resolved()
    {
        var root = Path.Combine(Path.GetTempPath(), "OmsiLaunch-Vehicle-" + Guid.NewGuid().ToString("N"));
        void Write(string text, params string[] path) { var file = Path.Combine(path.Prepend(root).ToArray()); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text, Encoding.Latin1); }
        try
        {
            Write("[friendlyname]\r\nGrundorf\r\n", "maps", "Grundorf", "global.cfg");
            Write("[friendlyname]\r\nMercedes\r\nCitaro\r\n", "Vehicles", "Citaro", "Citaro.bus");
            Write("[friendlyname]\r\nMAN\r\nSD200\r\n", "Vehicles", "SD200", "SD200.bus");
            Write("[item]\r\nRot\r\nred.bmp\r\n\r\n[item]\r\nGrün Süd\r\ngreen.bmp\r\n", "Vehicles", "Citaro", "Texture", "Werbung.cti");
            Write("[name]\r\nGrundorf (Süd)\r\n", "Vehicles", "Citaro", "Grundorf.hof");
            Write("no name here\r\n", "Vehicles", "Citaro", "Unnamed.hof");
            Write("[name]\r\nSpandau\r\n", "Vehicles", "SD200", "Spandau.hof");

            Require(Resolve(root, new(Text(Bus), Text(Paint), Text(Hof), Text(" 4711 "), Text("B-V 4711"))).Vehicle == new StartPlayerVehicle(Bus, "Grün Süd", "Grundorf (Süd)", "4711", "B-V 4711"), "every item resolves to what OMSI compares");
            Require(Resolve(root, new(Text("vehicles/citaro/citaro.bus"), Unset, Unset, Unset, Unset)).Vehicle == new StartPlayerVehicle(Bus), "a model alone keeps OMSI's own choices");
            Require(Resolve(root, new(Unset, Unset, Unset, Unset, Unset)) is { Vehicle: null, Problems.Count: 0 }, "an empty request asks for nothing");

            Refused(root, new(Text(@"Vehicles\None\None.bus"), Unset, Unset, Unset, Unset), "OL_E_VEHICLE_NOT_FOUND");
            Refused(root, new(Text(Bus), Text(@"Vehicles\Citaro\Texture\Werbung.cti#item:9"), Unset, Unset, Unset), "OL_E_REPAINT_NOT_FOUND");
            Refused(root, new(Text(Bus), Unset, Text(@"Vehicles\Citaro\None.hof"), Unset, Unset), "OL_E_HOF_NOT_FOUND");
            Refused(root, new(Text(Bus), Unset, Text(@"Vehicles\Citaro\Unnamed.hof"), Unset, Unset), "OL_E_HOF_NOT_FOUND");
            Refused(root, new(Text(Bus), Unset, Text(@"Vehicles\SD200\Spandau.hof"), Unset, Unset), "OL_E_HOF_INVALID");
            Refused(root, new(Unset, Unset, Unset, Text("4711"), Unset), "OL_E_INVALID_ARGUMENT");
            Refused(root, new(Text(Bus), Unset, Unset, Text("47\n11"), Unset), "OL_E_INVALID_ARGUMENT");
            Refused(root, new(Text(Bus), Unset, Unset, Unset, Text(new string('X', 65))), "OL_E_INVALID_ARGUMENT");

            // A HOF the session itself installs counts; one it removes does not.
            if (OperatingSystem.IsWindows())
            {
                var installed = Spec(root, new(Text(Bus), Unset, Text(@"Vehicles\Citaro\Spandau.hof"), Unset, Unset)) with { HofManagement = new HofManagementSpec(new[] { new HofOperationSpec(HofSourceKind.Vehicle, @"Vehicles\SD200", new[] { Bus }, HofApplyMode.Mirror) }) };
                Require(PlayerVehicleResolver.Resolve(installed, new FileSystemContentCatalog(root)).Vehicle?.Hof == "Spandau", "a HOF installed by the session resolves");
                var removed = installed with { PlayerVehicle = OptionalValue<PlayerVehicleSpec>.Set(new(Text(Bus), Unset, Text(Hof), Unset, Unset)) };
                Require(PlayerVehicleResolver.Resolve(removed, new FileSystemContentCatalog(root)).Problems.Any(x => x.Code == "OL_E_HOF_NOT_FOUND"), "a HOF removed by the session is refused");
            }

            var planned = Plan(Spec(root, new(Text(Bus), Text(Paint), Text(Hof), Unset, Unset)));
            Require(!planned.UnsupportedRequestedFeatures.Any(x => x.Name.StartsWith("player-vehicle.", StringComparison.Ordinal)), "a NEW_MAP player vehicle must not be unsupported");
            Require(!planned.Diagnostics.Any(x => x.Code is "OL_E_CAPABILITY_UNAVAILABLE" or "OL_E_VEHICLE_NOT_FOUND" or "OL_E_REPAINT_NOT_FOUND" or "OL_E_HOF_NOT_FOUND"), "a valid player vehicle must be planned: " + string.Join("; ", planned.Diagnostics.Select(x => x.Code)));
            var situation = Spec(root, new(Text(Bus), Unset, Unset, Unset, Unset)); situation = situation with { World = situation.World with { Mode = WorldMode.SavedSituation } };
            Require(PlayerVehicleResolver.Resolve(situation, new FileSystemContentCatalog(root)).Vehicle is null && Plan(situation).UnsupportedRequestedFeatures.Any(x => x.Name == "player-vehicle.model"), "a saved situation brings its own vehicle");
            Require(PlayerVehicleResolver.ResolveForStart(Spec(root, new(Text(Bus), Unset, Unset, Unset, Unset)), new FileSystemContentCatalog(root)) is not null, "a resolved vehicle starts");
            Require(PlayerVehicleResolver.ResolveForStart(situation with { PlayerVehicle = OptionalValue<PlayerVehicleSpec>.Unset }, new FileSystemContentCatalog(root)) is null, "no request starts without a vehicle");
            var applied = Spec(root, new(Text(Bus), Unset, Text(Hof), Unset, Unset)) with { HofManagement = new HofManagementSpec(new[] { new HofOperationSpec(HofSourceKind.Vehicle, @"Vehicles\SD200", new[] { Bus }, HofApplyMode.Mirror) }) };
            Require(PlayerVehicleResolver.ResolveForStart(applied, new FileSystemContentCatalog(root))?.Hof.Length > 0, "the start reads the HOF from the applied files, not from a rebuilt HOF plan");
            var gone = "";
            try { PlayerVehicleResolver.ResolveForStart(Spec(root, new(Text(@"Vehicles\SD200\gone.bus"), Unset, Unset, Unset, Unset)), new FileSystemContentCatalog(root)); }
            catch (InvalidOperationException exception) { gone = exception.Message; }
            Require(gone.StartsWith("OL_E_VEHICLE_NOT_FOUND: ", StringComparison.Ordinal), "a vehicle gone since the plan must fail the start");
            Console.WriteLine("PASS player-vehicle.resolved");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static readonly OptionalValue<string> Unset = OptionalValue<string>.Unset;
    private static OptionalValue<string> Text(string value) => OptionalValue<string>.Set(value);
    private static PlayerVehicleResolver.Result Resolve(string root, PlayerVehicleSpec vehicle) => PlayerVehicleResolver.Resolve(Spec(root, vehicle), new FileSystemContentCatalog(root));

    private static void Refused(string root, PlayerVehicleSpec vehicle, string code)
    {
        var result = Resolve(root, vehicle);
        Require(result.Vehicle is null && result.Problems.Any(x => x.Code == code), "expected " + code + ", got " + string.Join("; ", result.Problems.Select(x => x.Code)));
    }

    private static SessionPlan Plan(LaunchSpec spec) => new SessionPlanner(new OmsiLaunch.Process.CurrentWindowsX64Platform()).PlanAsync(spec).GetAwaiter().GetResult();

    private static LaunchSpec Spec(string root, PlayerVehicleSpec vehicle)
    {
        var none = new Dictionary<string, OptionalValue<string>>();
        return new LaunchSpec(new(root), new(WorldMode.NewMap, OptionalValue<string>.Set(@"maps\Grundorf\global.cfg"), OptionalValue<string>.Unset, OptionalValue<int>.Set(0)), new(DateTimeMode.Unset, OptionalValue<SemanticDate>.Unset), new(DateTimeMode.Unset, OptionalValue<SemanticTime>.Unset), OptionalValue<PlayerVehicleSpec>.Set(vehicle), new(none, none, none, none, none, none, none, none), new());
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
