using System.Globalization;

namespace OmsiLaunch.Configuration;

// One key or one controller button of the session, given as a setting:
//
//   keyboard.<vehicles|game>.<action>      = [Ctrl+][Shift+]<key> [repeat|once] | none
//   controller.<device>.button.<number>    = <action> [repeat|once] | none
//
// The action is OMSI's own name for it, as its files write it: a script trigger
// of the vehicle or one of the program's own commands. Everything else in the
// file stays as it is.
public static class InputBindings
{
    public const string KeyboardFile = @"Inputs\keyboard.cfg";
    public const string ControllerFile = @"Inputs\gamectrler.cfg";
    private const string KeyboardPrefix = "keyboard.", ControllerPrefix = "controller.", ButtonPart = ".button.";
    private const int MaximumButtons = 128;

    // DirectInput scan codes, named by the position of the key on a US keyboard.
    private static readonly IReadOnlyDictionary<string, int> Keys = BuildKeys();
    // OMSI handles these through its modifier flags and drops them as keys.
    private static readonly HashSet<int> Modifiers = new() { 0x1D, 0x2A, 0x36, 0x9D };

    public static IReadOnlyCollection<string> KeyNames => Keys.Keys.ToArray();

    // The file a setting of this kind belongs to; null for every other key.
    public static string? FileOf(string key) =>
        TryKeyboard(key, out _, out _) ? KeyboardFile : TryButton(key, out _, out _) ? ControllerFile : null;

    public static IConfigSemanticPatch CreatePatch(string key, string value)
    {
        value = value.Trim();
        if (TryKeyboard(key, out var section, out var action))
        {
            var (text, repeat) = Repeat(value);
            var binding = ParseKeys(text) ?? throw Invalid(key, "expected [Ctrl+][Shift+]<key> [repeat|once], or none");
            return new KeyPatch(section, new KeyboardBinding(action, binding.Key, binding.Ctrl, binding.Shift), repeat);
        }
        if (TryButton(key, out var device, out var button))
        {
            var (text, repeat) = Repeat(value);
            if (!IsAction(text)) throw Invalid(key, "expected an OMSI action name, or none");
            return new ButtonPatch(device, button, text.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : text, repeat);
        }
        throw new ArgumentException("OL_E_UNKNOWN_SETTING: " + key, nameof(key));
    }

    private static bool TryKeyboard(string key, out string section, out string action)
    {
        section = action = "";
        if (!key.StartsWith(KeyboardPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var parts = key[KeyboardPrefix.Length..].Split('.', 2);
        if (parts.Length != 2 || !IsAction(parts[1])) return false;
        section = parts[0].ToLowerInvariant(); action = parts[1];
        return section is "vehicles" or "game";
    }

    // A device name can hold dots, so the button number is taken from the end.
    private static bool TryButton(string key, out string device, out int button)
    {
        device = ""; button = 0;
        if (!key.StartsWith(ControllerPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var split = key.LastIndexOf(ButtonPart, StringComparison.OrdinalIgnoreCase);
        if (split <= ControllerPrefix.Length || !int.TryParse(key[(split + ButtonPart.Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out button)) return false;
        device = key[ControllerPrefix.Length..split];
        return button is >= 1 and <= MaximumButtons && !device.Any(char.IsControl);
    }

    private static bool IsAction(string text) => text.Length is > 0 and <= 128 && text.Trim().Length == text.Length && !text.StartsWith('[') && !text.Any(char.IsControl);

    private static (string Text, bool? Repeat) Repeat(string value)
    {
        if (value.EndsWith(" repeat", StringComparison.OrdinalIgnoreCase)) return (value[..^7].TrimEnd(), true);
        if (value.EndsWith(" once", StringComparison.OrdinalIgnoreCase)) return (value[..^5].TrimEnd(), false);
        return (value, null);
    }

    private static (int Key, bool Ctrl, bool Shift)? ParseKeys(string text)
    {
        // OMSI loads the default of an action its file does not name, so an
        // unassigned action keeps its entry, with a code no key sends.
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase)) return (0, false, false);
        bool ctrl = false, shift = false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        foreach (var modifier in parts[..^1])
        {
            if (modifier.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) && !ctrl) ctrl = true;
            else if (modifier.Equals("Shift", StringComparison.OrdinalIgnoreCase) && !shift) shift = true;
            else return null;
        }
        var name = parts[^1];
        if (name.StartsWith('#') ? !int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var code) : !Keys.TryGetValue(name, out code)) return null;
        return code is < 1 or > 255 || Modifiers.Contains(code) ? null : (code, ctrl, shift);
    }

    private static ArgumentException Invalid(string key, string expected) => new("OL_E_INVALID_SETTING_VALUE: " + key + ": " + expected + ".", "value");

    private static IReadOnlyDictionary<string, int> BuildKeys()
    {
        var keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Escape"] = 0x01, ["Minus"] = 0x0C, ["Equals"] = 0x0D, ["Backspace"] = 0x0E, ["Tab"] = 0x0F, ["LeftBracket"] = 0x1A, ["RightBracket"] = 0x1B, ["Enter"] = 0x1C,
            ["Semicolon"] = 0x27, ["Apostrophe"] = 0x28, ["Grave"] = 0x29, ["Backslash"] = 0x2B, ["Comma"] = 0x33, ["Period"] = 0x34, ["Slash"] = 0x35, ["LeftAlt"] = 0x38, ["Space"] = 0x39,
            ["CapsLock"] = 0x3A, ["NumLock"] = 0x45, ["ScrollLock"] = 0x46, ["Oem102"] = 0x56, ["F11"] = 0x57, ["F12"] = 0x58, ["RightAlt"] = 0xB8, ["Pause"] = 0xC5,
            ["Home"] = 0xC7, ["Up"] = 0xC8, ["PageUp"] = 0xC9, ["Left"] = 0xCB, ["Right"] = 0xCD, ["End"] = 0xCF, ["Down"] = 0xD0, ["PageDown"] = 0xD1, ["Insert"] = 0xD2, ["Delete"] = 0xD3,
            ["NumpadMultiply"] = 0x37, ["NumpadMinus"] = 0x4A, ["NumpadPlus"] = 0x4E, ["NumpadDecimal"] = 0x53, ["NumpadEnter"] = 0x9C, ["NumpadDivide"] = 0xB5,
            ["Numpad7"] = 0x47, ["Numpad8"] = 0x48, ["Numpad9"] = 0x49, ["Numpad4"] = 0x4B, ["Numpad5"] = 0x4C, ["Numpad6"] = 0x4D, ["Numpad1"] = 0x4F, ["Numpad2"] = 0x50, ["Numpad3"] = 0x51, ["Numpad0"] = 0x52,
        };
        void Row(string names, int first) { for (var index = 0; index < names.Length; index++) keys[names[index].ToString()] = first + index; }
        Row("1234567890", 0x02); Row("QWERTYUIOP", 0x10); Row("ASDFGHJKL", 0x1E); Row("ZXCVBNM", 0x2C);
        for (var index = 1; index <= 10; index++) keys["F" + index.ToString(CultureInfo.InvariantCulture)] = 0x3A + index;
        return keys;
    }

    private sealed record KeyPatch(string Section, KeyboardBinding Binding, bool? Repeat) : IConfigSemanticPatch
    {
        public string FileName => KeyboardFile;
        public byte[] Apply(byte[] source) { var document = new KeyboardDocument(source); document.SetBinding(Section, Binding, Repeat); return document.Serialize(); }
    }

    private sealed record ButtonPatch(string Device, int Button, string Action, bool? Repeat) : IConfigSemanticPatch
    {
        public string FileName => ControllerFile;
        public byte[] Apply(byte[] source) { var document = new GameControllerDocument(source); document.SetButton(Device, Button, Action, Repeat); return document.Serialize(); }
    }
}
