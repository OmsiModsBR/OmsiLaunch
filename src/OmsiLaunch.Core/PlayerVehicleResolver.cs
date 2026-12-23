using OmsiLaunch.Api;
using OmsiLaunch.Content;

namespace OmsiLaunch.Core;

// Resolves LaunchSpec.PlayerVehicle into the startup handoff's
// StartPlayerVehicle. OMSI compares a repaint and a HOF by name, so their
// installed identities become the names the files declare. A vehicle is null
// when none is requested or when the request cannot be applied; the planner
// reports the reasons.
public static class PlayerVehicleResolver
{
    public const int MaxTextLength = 64;

    public sealed record Result(
        StartPlayerVehicle? Vehicle,
        IReadOnlyList<ContentIdentity> Resolved,
        IReadOnlyList<LaunchDiagnostic> Problems,
        IReadOnlyList<string> Capabilities,
        string? Unsupported);

    public static Result Resolve(LaunchSpec spec, FileSystemContentCatalog catalog)
    {
        var resolved = new List<ContentIdentity>();
        var problems = new List<LaunchDiagnostic>();
        var requested = new List<string>();
        if (!spec.PlayerVehicle.IsSet || spec.PlayerVehicle.Value is not { } player) return new(null, resolved, problems, requested, null);
        if (player.Model.IsSet) requested.Add("player-vehicle.model");
        if (player.Repaint.IsSet) requested.Add("player-vehicle.repaint");
        if (player.Hof.IsSet) requested.Add("player-vehicle.hof");
        if (player.FleetNumber.IsSet) requested.Add("player-vehicle.fleet-number");
        if (player.Registration.IsSet) requested.Add("player-vehicle.registration");
        if (requested.Count == 0) return new(null, resolved, problems, requested, null);
        var unsupported = spec.World.Mode == WorldMode.NewMap ? null : "Only a NEW_MAP session creates the player's vehicle; a saved situation brings its own.";
        if (!player.Model.IsSet)
        {
            problems.Add(new(PublicErrorCodes.INVALID_ARGUMENT, "A player vehicle request needs the vehicle model."));
            return new(null, resolved, problems, requested, unsupported);
        }

        VehicleContent vehicle;
        try { vehicle = catalog.ResolveVehicle(player.Model.Value!); }
        catch (FileNotFoundException)
        {
            problems.Add(new(PublicErrorCodes.VEHICLE_NOT_FOUND, "The requested player vehicle is not installed: " + player.Model.Value));
            return new(null, resolved, problems, requested, unsupported);
        }
        resolved.Add(new(vehicle.Identity, "vehicle", vehicle.DisplayName));

        var repaintName = "";
        if (player.Repaint.IsSet)
        {
            var repaint = catalog.EnumerateRepaints(vehicle.Identity).FirstOrDefault(x => Same(x.Identity, player.Repaint.Value!));
            if (repaint is null || string.IsNullOrWhiteSpace(repaint.DisplayName)) problems.Add(new(PublicErrorCodes.REPAINT_NOT_FOUND, "The player vehicle has no such repaint: " + player.Repaint.Value));
            else { repaintName = repaint.DisplayName.Trim(); resolved.Add(new(repaint.Identity, "repaint", repaintName)); }
        }

        var hofName = "";
        if (player.Hof.IsSet)
        {
            var identity = Normalize(player.Hof.Value!);
            var name = HofName(spec, catalog, identity);
            if (name is null) problems.Add(new(PublicErrorCodes.HOF_NOT_FOUND, "The requested HOF is not installed or declares no name: " + identity));
            else if (!Same(Folder(identity), Folder(vehicle.Identity))) problems.Add(new(PublicErrorCodes.HOF_INVALID, "The HOF must be in the player vehicle's own folder, " + Folder(vehicle.Identity) + ": " + identity));
            else { hofName = name; resolved.Add(new(identity, "hof", name)); }
        }

        var fleetNumber = Text(player.FleetNumber, "fleet number", problems);
        var registration = Text(player.Registration, "registration", problems);
        var usable = problems.Count == 0 && unsupported is null;
        return new(usable ? new StartPlayerVehicle(vehicle.Identity, repaintName, hofName, fleetNumber, registration) : null, resolved, problems, requested, unsupported);
    }

    // The files can change after the plan (a module's session program runs in
    // between): a request that no longer resolves fails the start, it is never
    // dropped. The session's HOF operations are already applied here, so the
    // installed files are read as they are: rebuilding the HOF plan from them
    // could name another file when one operation's target is another's source.
    public static StartPlayerVehicle? ResolveForStart(LaunchSpec spec, FileSystemContentCatalog catalog)
    {
        var result = Resolve(spec with { HofManagement = null }, catalog);
        return result.Problems.Count == 0 ? result.Vehicle : throw new InvalidOperationException(result.Problems[0].Code + ": " + result.Problems[0].Message);
    }

    // The session may write or remove the HOF itself (HofManagement), before
    // OMSI starts; that outcome wins over what is installed now.
    private static string? HofName(LaunchSpec spec, FileSystemContentCatalog catalog, string identity)
    {
        try
        {
            var plan = HofPlanner.Build(spec);
            foreach (var (path, bytes) in plan.Overlays) if (Same(path, identity)) return FileSystemContentCatalog.ReadHofName(bytes);
            if (plan.Deletions.Any(path => Same(path, identity))) return null;
        }
        catch (Exception exception) when (exception is HofPlanningException or IOException or UnauthorizedAccessException) { /* The planner reports the HOF operations on their own. */ }
        try { return FileSystemContentCatalog.ReadHofName(File.ReadAllBytes(catalog.ResolveHof(identity).AbsolutePath)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string Text(OptionalValue<string> value, string field, List<LaunchDiagnostic> problems)
    {
        var text = value.IsSet ? (value.Value ?? "").Trim() : "";
        if (text.Length <= MaxTextLength && !text.Any(char.IsControl)) return text;
        problems.Add(new(PublicErrorCodes.INVALID_ARGUMENT, "The player vehicle " + field + " is limited to " + MaxTextLength + " characters on one line."));
        return "";
    }

    private static string Normalize(string identity) => identity.Replace('/', '\\');
    private static string Folder(string identity) { var normalized = Normalize(identity); var end = normalized.LastIndexOf('\\'); return end < 0 ? "" : normalized[..end]; }
    private static bool Same(string left, string right) => Normalize(left).Equals(Normalize(right), StringComparison.OrdinalIgnoreCase);
}
