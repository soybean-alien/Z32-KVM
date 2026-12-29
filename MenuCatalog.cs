// Z32 KVM by soybean_alien
namespace Z32KVM;

enum MenuKind { Slider, Choice, Action, ReadOnly }

/// <summary>One line in the on-PC monitor menu.</summary>
sealed record MenuItemInfo(byte Code, string Group, string Name, MenuKind Kind, IReadOnlyList<(int value, string name)> Options);

/// <summary>
/// Turns the setting codes a monitor lists into menu lines. Only standard, documented settings can be changed.
/// Anything else, including the maker's own codes, is shown but never written. No Windows calls.
/// </summary>
static class MenuCatalog
{
    public const string Picture = "Picture", Colour = "Colour", Sound = "Sound", Screen = "Input and menu",
                        Reset = "Reset", Other = "Shown only (not standard, so not changed from here)";
    static readonly string[] GroupOrder = { Picture, Colour, Sound, Screen, Reset, Other };

    static readonly Dictionary<byte, (string group, string name)> Sliders = new()
    {
        [0x10] = (Picture, "Brightness"), [0x12] = (Picture, "Contrast"), [0x13] = (Picture, "Backlight"), [0x6B] = (Picture, "Backlight level"),
        [0x87] = (Picture, "Sharpness"),
        [0x16] = (Colour, "Red"), [0x18] = (Colour, "Green"), [0x1A] = (Colour, "Blue"),
        [0x8A] = (Colour, "Saturation"), [0x90] = (Colour, "Hue"),
        [0x6C] = (Colour, "Black level, red"), [0x6E] = (Colour, "Black level, green"), [0x70] = (Colour, "Black level, blue"),
        [0x62] = (Sound, "Volume"),
    };

    static readonly Dictionary<byte, (string group, string name)> Choices = new()
    {
        [0xDC] = (Picture, "Picture mode"), [0x66] = (Picture, "Ambient light sensor"), [0x86] = (Picture, "Picture size"),
        [0x14] = (Colour, "Colour preset"), [0x8D] = (Sound, "Mute"),
        [0x60] = (Screen, "Input"), [0xCC] = (Screen, "Menu language"), [0xCA] = (Screen, "Monitor's own menu"),
    };

    static readonly Dictionary<byte, string> Actions = new()
    {
        [0x05] = "Reset brightness and contrast", [0x08] = "Reset colour", [0x04] = "Factory reset",
    };

    // Signal timing, change flags and power (which has its own button) aren't useful as menu lines.
    static readonly HashSet<byte> Hidden = new() { 0x02, 0x06, 0x0A, 0x1E, 0x1F, 0x52, 0xAC, 0xAE, 0xB0, 0xB6, 0xC0, 0xC6, 0xC8, 0xC9, 0xD6, 0xDF };

    // On/off settings that some monitors list without their values.
    static readonly HashSet<byte> TwoWay = new() { 0x66, 0x8D, 0xCA };

    /// <param name="listed">Codes the monitor says it has.</param>
    /// <param name="valuesFor">Values it lists for a code, or empty.</param>
    /// <param name="nameFor">The app's own name for a value (inputs, colour presets), or null.</param>
    public static List<MenuItemInfo> Build(IEnumerable<byte> listed, Func<byte, IReadOnlyList<byte>> valuesFor, Func<byte, int, string?> nameFor)
    {
        var items = new List<MenuItemInfo>();
        var none = Array.Empty<(int, string)>();
        foreach (var code in listed.Distinct().Where(c => !Hidden.Contains(c)))
        {
            if (Sliders.TryGetValue(code, out var s)) items.Add(new(code, s.group, s.name, MenuKind.Slider, none));
            else if (Actions.TryGetValue(code, out var a)) items.Add(new(code, Reset, a, MenuKind.Action, none));
            else if (Choices.TryGetValue(code, out var c))
            {
                var values = valuesFor(code).Select(v => (int)v).ToList();
                if (values.Count == 0 && TwoWay.Contains(code)) values = new() { 1, 2 };
                items.Add(new(code, c.group, c.name, values.Count > 0 ? MenuKind.Choice : MenuKind.ReadOnly,
                    values.Select(v => (v, nameFor(code, v) ?? ValueName(code, v))).ToList()));
            }
            else items.Add(new(code, Other, $"{(code >= 0xE0 ? "Maker's own setting" : "Setting")} 0x{code:X2}", MenuKind.ReadOnly, none));
        }
        var order = Sliders.Keys.Concat(Choices.Keys).Concat(Actions.Keys).ToList();
        return items.OrderBy(i => Array.IndexOf(GroupOrder, i.Group))
                    .ThenBy(i => order.IndexOf(i.Code) is var n && n < 0 ? 999 : n).ThenBy(i => i.Code).ToList();
    }

    public static string ValueName(byte code, int value) => (code, value) switch
    {
        (0xDC, _) => TestRun.PictureModeName(value) is var n ? char.ToUpper(n[0]) + n[1..] : "",
        (0x66, 1) => "Off", (0x66, 2) => "On",
        (0x8D, 1) => "Muted", (0x8D, 2) => "Sound on",
        (0xCA, 1) => "Locked (buttons can't open it)", (0xCA, 2) => "Unlocked",
        (0x86, 1) => "Original size", (0x86, 2) => "Largest without stretching", (0x86, 7) => "Stretch to fill",
        (0xCC, 0x01) => "Chinese (traditional)", (0xCC, 0x02) => "English", (0xCC, 0x03) => "French", (0xCC, 0x04) => "German",
        (0xCC, 0x05) => "Italian", (0xCC, 0x06) => "Japanese", (0xCC, 0x07) => "Korean", (0xCC, 0x08) => "Portuguese (Portugal)",
        (0xCC, 0x09) => "Russian", (0xCC, 0x0A) => "Spanish", (0xCC, 0x0B) => "Swedish", (0xCC, 0x0C) => "Turkish",
        (0xCC, 0x0D) => "Chinese (simplified)", (0xCC, 0x0E) => "Portuguese (Brazil)", (0xCC, 0x14) => "Dutch",
        _ => $"Option {value}",
    };
}
