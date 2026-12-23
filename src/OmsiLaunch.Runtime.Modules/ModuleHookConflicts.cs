using System.Text;
using System.Text.RegularExpressions;
using OmsiLaunch.Api;

namespace OmsiLaunch.Runtime.Modules;

// An active OMSI plugin, or a d3d9.dll next to Omsi.exe, that works on the
// same Direct3D function as a module of the session.
public sealed record ModuleHookConflict(string ModuleId, string Library, string Function);

// Two components that hook the same function can undo each other's hook, or
// leave one behind when the session ends (OL_E_MODULE_CLEANUP_INCOMPLETE). The
// plan warns about it. The evidence is the function names inside the files:
// it says the component knows the function, not that it hooks it, so this is
// never an error. Modules among themselves share hooks through the bridge.
public static class ModuleHookConflicts
{
    private const long MaxFileBytes = 64L * 1024 * 1024;
    private static readonly Regex Functions = new(@"(?<![A-Za-z0-9_])(D3DX(?:Create|Load|Save|Fill|Filter)[A-Za-z0-9]{3,60}|Direct3DCreate9(?:Ex)?)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant);

    public static IReadOnlyList<ModuleHookConflict> Find(string installationRoot, IReadOnlyList<DiscoveredModule> discovered, IReadOnlyList<PlannedModule> planned, IReadOnlyDictionary<string, string> activePlugins)
    {
        var result = new List<ModuleHookConflict>();
        var plugins = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in planned)
        {
            var found = discovered.FirstOrDefault(x => x.Manifest?.Id == module.Id);
            if (found?.Manifest is not { } manifest) continue;
            var capabilities = manifest.RequiredCapabilities.Concat(manifest.OptionalCapabilities).ToHashSet(StringComparer.Ordinal);
            var device = capabilities.Contains("bridge.hooks.d3d9");
            if (device && File.Exists(Path.Combine(installationRoot, "d3d9.dll"))) result.Add(new(module.Id, "d3d9.dll", "Direct3DCreate9"));
            if (!device && !capabilities.Contains("bridge.hooks.iat")) continue;
            var own = manifest.Components.SelectMany(x => Named(Path.Combine(found.Directory, x.Path))).ToHashSet(StringComparer.Ordinal);
            if (device) { own.Add("Direct3DCreate9"); own.Add("Direct3DCreate9Ex"); }
            foreach (var library in activePlugins.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (library.StartsWith("OmsiLaunch.", StringComparison.OrdinalIgnoreCase)) continue;
                if (!plugins.TryGetValue(library, out var names)) plugins[library] = names = Named(Path.Combine(installationRoot, "plugins", library));
                foreach (var name in names.Where(own.Contains).OrderBy(x => x, StringComparer.Ordinal).Take(1)) result.Add(new(module.Id, @"plugins\" + library, name));
            }
        }
        return result;
    }

    private static IReadOnlySet<string> Named(string path)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return names;
            var bytes = File.ReadAllBytes(path);
            // Import tables and native strings are ANSI; managed strings are UTF-16.
            foreach (Match match in Functions.Matches(Encoding.Latin1.GetString(bytes))) names.Add(match.Value);
            foreach (var offset in new[] { 0, 1 })
                if (bytes.Length > offset) foreach (Match match in Functions.Matches(Encoding.Unicode.GetString(bytes, offset, bytes.Length - offset))) names.Add(match.Value);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return names;
    }
}
