using System.Text.Json;
using OmsiLaunch.Core;
using OmsiLaunch.Process;

// What a session tells people when it fails, and what the diagnostics
// switches change.
internal static class SessionDiagnosticsTests
{
    public static void FailureText()
    {
        Expect("{\"name\":\"world.failed\",\"data\":{\"native_status\":\"12\",\"detail\":\"the vehicle has no repaint named 'Rot'\"}}", "OMSI did not start the requested world: the vehicle has no repaint named 'Rot'.");
        Expect("{\"name\":\"world.failed\",\"data\":{\"native_status\":\"5\",\"map\":\"maps\\\\Grundorf\\\\global.cfg\"}}", @"OMSI did not start the requested world (maps\Grundorf\global.cfg): OMSI bridge status 5.");
        Expect("{\"name\":\"world.failed\"}", "OMSI did not start the requested world.");
        using var document = JsonDocument.Parse("{\"data\":{\"capabilities\":\"world.new-map\"}}");
        var failure = OmsiLaunchService.Failure("OL_E_CAPABILITY_UNRESOLVED", "Needed", document.RootElement);
        Require(failure.Message == "Needed: world.new-map." && failure.Data!["capabilities"] == "world.new-map", "the event's fields stay in the diagnostic");
        Console.WriteLine("PASS session.failure-text");
    }

    public static void Switches()
    {
        Require(new StartupProcessRequest(@"C:\OMSI 2\Omsi.exe", @"C:\OMSI 2", new Dictionary<string, string>()).CommandLine == "\"C:\\OMSI 2\\Omsi.exe\"", "OMSI starts without switches by default");
        Require(new StartupProcessRequest(@"C:\OMSI 2\Omsi.exe", @"C:\OMSI 2", new Dictionary<string, string>(), new[] { "-logall" }).CommandLine == "\"C:\\OMSI 2\\Omsi.exe\" -logall", "OmsiLogAll passes OMSI's own switch");
        var root = Path.Combine(Path.GetTempPath(), "OmsiLaunch-Trace-" + Guid.NewGuid().ToString("N"));
        try
        {
            var silent = new HostTrace(root, Guid.NewGuid(), enabled: false); silent.Write("X");
            Require(!Directory.Exists(root), "Log false writes nothing");
            var trace = new HostTrace(root, Guid.NewGuid()); trace.Write("X", "y");
            Require(File.ReadAllText(trace.Path).Contains("\tX\ty", StringComparison.Ordinal), "the host trace is written by default");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine("PASS session.diagnostics-switches");
    }

    private static void Expect(string json, string expected)
    {
        using var document = JsonDocument.Parse(json);
        var message = OmsiLaunchService.Failure("OL_E_WORLD_START_FAILED", "OMSI did not start the requested world", document.RootElement).Message;
        Require(message == expected, "unexpected failure text: " + message);
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
