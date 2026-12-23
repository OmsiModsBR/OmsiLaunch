using System.Text;
using OmsiLaunch.Configuration;

// One key or one controller button at a time: only its own lines change.
internal static class InputBindingTests
{
    private const string Keyboard = "[game]\r\n\r\n[entry]\r\nhelp\r\n59\r\n0\r\n\r\n[vehicles]\r\n\r\n[entry]\r\nkw_door\r\n30\r\n5\r\n\r\n[entry]\r\nhelp\r\n35\r\n1\r\n";
    private const string Controller = "[ctrl]\r\nWheel v1.2\r\n1\r\n[buttons]\r\n2\r\nkw_door\r\n1\r\n\r\n0\r\n[FFScale]\r\n1.00\r\n1.00\r\n";

    public static void Run()
    {
        // The two sections keep separate entries of the same action, and the repeat flag stays.
        Same(Keyboard, "keyboard.vehicles.help", "Shift+F5", Keyboard.Replace("help\r\n35\r\n1", "help\r\n63\r\n3"));
        Same(Keyboard, "keyboard.game.help", "Ctrl+#200 repeat", Keyboard.Replace("help\r\n59\r\n0", "help\r\n200\r\n5"));
        Same(Keyboard, "keyboard.vehicles.KW_DOOR", "none once", Keyboard.Replace("kw_door\r\n30\r\n5", "kw_door\r\n0\r\n0"));
        // A new action goes to the end of its own section.
        Same(Keyboard, "keyboard.game.pause", "P", Keyboard.Replace("59\r\n0\r\n", "59\r\n0\r\n\r\n[entry]\r\npause\r\n25\r\n0\r\n"));
        Same("", "keyboard.vehicles.kw_door", "D repeat", "[vehicles]\r\n\r\n[entry]\r\nkw_door\r\n32\r\n1\r\n".Replace("\r\n", "\n"));
        // OMSI moves quicksave to [game], so the entry is changed where it is.
        Same("[vehicles]\r\n[entry]\r\nquicksave\r\n31\r\n4\r\n", "keyboard.game.quicksave", "F6", "[vehicles]\r\n[entry]\r\nquicksave\r\n64\r\n0\r\n");

        Same(Controller, "controller.Wheel v1.2.button.2", "kw_horn repeat", Controller.Replace("\r\n\r\n0\r\n[FF", "\r\nkw_horn\r\n1\r\n[FF"));
        Same(Controller, "controller.Wheel v1.2.button.1", "none", Controller.Replace("2\r\nkw_door", "2\r\n"));

        foreach (var value in new[] { "", "Ctrl", "LeftShift", "#42", "#256", "#0", "Alt+A", "Ctrl+Ctrl+A", "A+" })
            Refused(() => InputBindings.CreatePatch("keyboard.vehicles.kw_door", value), "OL_E_INVALID_SETTING_VALUE");
        Refused(() => InputBindings.CreatePatch("controller.Wheel v1.2.button.1", "[ctrl]"), "OL_E_INVALID_SETTING_VALUE");
        Refused(() => Apply(Controller, "controller.Other.button.1", "kw_door"), "OL_E_INVALID_ARGUMENT");
        Refused(() => Apply(Controller, "controller.Wheel v1.2.button.3", "kw_door"), "OL_E_INVALID_ARGUMENT");
        foreach (var key in new[] { "keyboard.kw_door", "keyboard.menu.kw_door", "keyboard.vehicles.", "controller.button.1", "controller.Wheel.button.0", "controller.Wheel.axis.1" })
            if (ConfigurationCatalog.TryGet(key, out _)) throw new InvalidOperationException("Accepted as a setting: " + key);
        if (!ConfigurationCatalog.TryGet("keyboard.vehicles.kw_door", out var setting) || setting.FileName != InputBindings.KeyboardFile) throw new InvalidOperationException("A key is not a setting of keyboard.cfg.");
        Console.WriteLine("PASS configuration.input-bindings");
    }

    private static string Apply(string source, string key, string value) => Encoding.Latin1.GetString(ConfigurationCatalog.CreatePatch(key, value).Apply(Encoding.Latin1.GetBytes(source)));

    private static void Same(string source, string key, string value, string expected)
    {
        var actual = Apply(source, key, value);
        if (actual != expected) throw new InvalidOperationException(key + " = " + value + " wrote:\n" + actual + "\nexpected:\n" + expected);
    }

    private static void Refused(Action action, string code)
    {
        try { action(); }
        catch (Exception exception) when (exception.Message.StartsWith(code, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("Not refused with " + code + ".");
    }
}
