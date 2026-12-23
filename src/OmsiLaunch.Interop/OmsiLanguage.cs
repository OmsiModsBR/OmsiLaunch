namespace OmsiLaunch.Interop;

// OMSI's interface language, as its options.cfg names it (for example ENG,
// DEU, FRA, PTB). Empty when the file does not say.
public static class OmsiLanguage
{
    public static string Read(string installationRoot)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(Path.Combine(installationRoot, "options.cfg"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (reader.ReadLine() is { } line)
                if (line.Trim().Equals("[language]", StringComparison.OrdinalIgnoreCase))
                {
                    var value = reader.ReadLine()?.Trim() ?? "";
                    return value.Length is > 0 and <= 32 && value.All(x => x is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_') ? value.ToUpperInvariant() : "";
                }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return "";
    }
}
