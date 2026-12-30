// Z32 KVM by soybean_alien
using System.Text;

namespace Z32KVM;

enum TestPhase { Steps, DarkScene, Watch }
enum MenuCheck { NotChecked, FadedToo, StayedBright }

/// <summary>One reading of the tested monitor. Null means it didn't answer.</summary>
sealed record TestSample(double Seconds, TestPhase Phase, int? Brightness, int? Contrast);
sealed record TestStep(int Percent, int Value, bool Accepted, int? ReadBack);
/// <summary>Something the user saw and marked while the test ran.</summary>
sealed record TestMark(double Seconds, TestPhase Phase, bool Flicker);

/// <summary>What one monitor test recorded, and what it points to. No Windows calls, so it can be tested anywhere.</summary>
sealed class TestRun
{
    public string MonitorName = "", Connection = "", Mode = "", ColorMode = "";
    public string? CompareName;
    public DateTime Started = DateTime.Now;
    public int BrightnessMax = 100;
    public int? OriginalBrightness;
    public int? UsageHours;
    public string? Firmware;
    public bool NightMode;
    public double WatchSeconds;
    public bool StoppedEarly;
    public string? Error;
    public string Restore = "";
    public readonly List<TestStep> Steps = new();
    public readonly List<TestSample> Samples = new();
    public readonly List<TestMark> Marks = new();
    // Every setting the monitor reports over DDC/CI, before and after.
    public Dictionary<byte, int> Before = new(), After = new();

    // Answers given at the end.
    public bool SawBlack, SawDarker, SawFlicker, CompareToo;
    public MenuCheck Menu;

    int Tolerance => Math.Max(1, (int)Math.Round(BrightnessMax * 0.02));
    IEnumerable<TestSample> Watch => Samples.Where(s => s.Phase == TestPhase.Watch);
    int Percent(int value) => (int)Math.Round(value * 100.0 / Math.Max(1, BrightnessMax));

    public bool CanRead => Samples.Any(s => s.Brightness != null) || Steps.Any(s => s.ReadBack != null);

    /// <summary>Three missed readings in a row, after it had been answering. One miss is normal on DDC/CI.</summary>
    public bool StoppedAnswering
    {
        get
        {
            if (!CanRead) return false;
            int missed = 0;
            foreach (var s in Samples)
            {
                missed = s.Brightness == null ? missed + 1 : 0;
                if (missed >= 3) return true;
            }
            return false;
        }
    }

    /// <summary>The brightness setting moved after the steps, though nothing here changed it. Needs two readings in a row.</summary>
    public (double seconds, int from, int to)? Drift
    {
        get
        {
            int? first = null;
            TestSample? off = null;
            foreach (var s in Samples.Where(s => s.Phase != TestPhase.Steps))   // set to 100% just before the dark scene
            {
                if (s.Brightness is not { } b) continue;
                first ??= b;
                if (Math.Abs(b - first.Value) <= Tolerance) { off = null; continue; }
                if (off != null) return (off.Seconds, first.Value, b);
                off = s;
            }
            return null;
        }
    }

    public List<TestStep> FailedSteps =>
        Steps.Where(s => !s.Accepted || Missed(s)).ToList();

    bool Missed(TestStep s) => s.ReadBack is { } r && Math.Abs(r - s.Value) > Tolerance;

    /// <summary>The one brightness it kept reporting while the steps asked for different ones, or null.</summary>
    public int? StuckAt
    {
        get
        {
            var read = Steps.Where(s => s.ReadBack != null).ToList();
            return read.Count >= 3 && read.Any(Missed) && read.Max(s => s.ReadBack) - read.Min(s => s.ReadBack) <= Tolerance
                ? read[0].ReadBack : null;
        }
    }

    string StepResult(TestStep s) => s.ReadBack is not { } r
        ? (s.Accepted ? "accepted, but it didn't report its brightness" : "refused")
        : !s.Accepted ? $"refused, reads {Percent(r)}%"
        : Missed(s) ? $"didn't take effect, still reads {Percent(r)}%"
        : $"worked, reads {Percent(r)}%";

    /// <summary>Darker was marked in the dark scene and never on the white screen: how dynamic contrast behaves.</summary>
    bool DarkOnlyInDarkScene
    {
        get
        {
            var darker = Marks.Where(m => !m.Flicker).ToList();
            return darker.Count > 0 && darker.All(m => m.Phase == TestPhase.DarkScene);
        }
    }

    // ---------------------------------------------------------------- eco, sensor and picture-mode settings
    public const byte LightSensor = 0x66, PictureMode = 0xDC, MenuLock = 0xCA;

    public static string PictureModeName(int v) => (v & 0xFF) switch
    {
        0x00 => "standard", 0x01 => "productivity", 0x02 => "mixed", 0x03 => "movie", 0x04 => "user", 0x05 => "games",
        0x06 => "sports", 0x07 => "professional", 0x08 => "standard, reduced power", 0x09 => "standard, low power",
        0x0A => "demonstration", 0xF0 => "dynamic contrast",
        _ => $"maker's own mode (0x{v & 0xFF:X2})",
    };

    /// <summary>Settings that are on right now and can dim the screen by themselves.</summary>
    public List<string> AutoDimmers()
    {
        var list = new List<string>();
        if (Before.TryGetValue(PictureMode, out var mode))
        {
            if ((mode & 0xFF) is 0x08 or 0x09) list.Add($"The monitor is in a power-saving picture mode ({PictureModeName(mode)}).");
            if ((mode & 0xFF) == 0xF0) list.Add("Dynamic contrast is on.");
        }
        if (Before.TryGetValue(LightSensor, out var sensor) && (sensor & 0xFF) == 2)
            list.Add("The ambient light sensor is on.");
        return list;
    }

    // Brightness is ours, the counters and "what changed" codes move on their own, and the rest are signal timing.
    static readonly HashSet<byte> Noisy = new() { 0x02, 0x10, 0x52, 0xAC, 0xAE, 0xC0, 0xC6 };

    public List<(byte code, int before, int after)> ChangedSettings() =>
        Before.Where(b => !Noisy.Contains(b.Key) && After.TryGetValue(b.Key, out var a) && a != b.Value)
              .Select(b => (b.Key, b.Value, After[b.Key])).OrderBy(x => x.Key).ToList();

    static string CodeName(byte code) => code switch
    {
        0x10 => "Brightness", 0xC0 => "Hours of use", 0xC9 => "Firmware", 0x12 => "Contrast", 0x14 => "Colour preset", 0x16 => "Red", 0x18 => "Green", 0x1A => "Blue", 0x13 => "Backlight control",
        0x60 => "Input", 0x62 => "Volume", 0x6B => "Backlight level", 0x6C => "Black level, red", 0x6E => "Black level, green",
        0x70 => "Black level, blue", 0x72 => "Gamma", 0x87 => "Sharpness", LightSensor => "Ambient light sensor",
        0xD6 => "Power", PictureMode => "Picture mode", MenuLock => "Monitor's own menu (1 locked, 2 unlocked)", 0xCC => "Menu language",
        >= 0xE0 => $"Maker's own setting 0x{code:X2}",
        _ => $"Setting 0x{code:X2}",
    };

    // ---------------------------------------------------------------- the answer
    /// <summary>A one-line likely cause, and what to do next.</summary>
    public (string headline, List<string> next) Conclude()
    {
        var next = new List<string>();
        bool saw = SawBlack || SawDarker || SawFlicker;
        string what = SawBlack ? "a black screen" : SawDarker && SawFlicker ? "fading and flicker" : SawDarker ? "fading" : "flicker";
        const string menuOff = "Turn off ECO (often one of the picture modes), DCR or dynamic contrast, and any auto brightness, then test again. Try Menu… in Z32 KVM first. If they aren't there, use the monitor's own menu.";
        const string swapPower = "Swap the power cable (and adapter, if it has one) and the wall outlet with a good monitor, then test again.";

        if (Error != null && Samples.Count == 0)
            return ("The test couldn't finish.", new() { "Click Refresh and try again." });

        if (saw && CompareToo)
        {
            next.Add("Look at what they share: the wall outlet or power strip, the PC, and its graphics driver or HDR setting.");
            next.Add("Run the test again with the tested monitor on a different outlet.");
            return ($"Both screens showed {what}, so it's probably not this one monitor.", next);
        }
        if (SawBlack)
        {
            if (Menu == MenuCheck.StayedBright)
            {
                next.Add("Try another video cable, port and input, and turn HDR off in Windows.");
                return ("The test pictures stayed black, but the monitor's own menu showed. The screen works: look at the cable, port or input.", next);
            }
            next.Add("Unplug everything from it for 5 minutes, then connect only the power, with a good monitor's power cable (and adapter, if it has one). Turn it on and look for a logo or \"No signal\".");
            next.Add("If it's still black, the fault is inside the monitor: use the warranty, have it repaired or recycle it.");
            return (CanRead && !StoppedAnswering
                ? "The screen stayed black, though the monitor still answers the PC. That points to a failed backlight, panel or power inside it."
                : "The screen stayed black and the monitor didn't keep answering the PC. That points to its power or electronics.", next);
        }
        if (StoppedAnswering)
        {
            next.Add("Try another video cable and port. If it still drops out, suspect the monitor's electronics or power.");
            next.Add("If you had the monitor's own menu open, test again without it: some monitors don't answer while it's open.");
            if (saw) next.Add(swapPower);
            return (saw ? $"The monitor stopped answering the PC, and you saw {what}." : "The monitor stopped answering the PC during the test.", next);
        }
        if (Drift is { } d)
        {
            next.Add(menuOff);
            next.Add("Close other apps that control brightness, then test again.");
            return ($"The brightness setting changed by itself, from {Percent(d.from)}% to {Percent(d.to)}%. That points to an automatic setting or another app, not a failing backlight.", next);
        }
        if (saw && AutoDimmers() is { Count: > 0 } auto)
        {
            next.AddRange(auto);
            next.Add(menuOff);
            return ($"You saw {what}, and the monitor has an automatic dimming setting on. Rule that out first.", next);
        }
        if (SawDarker && !SawFlicker && DarkOnlyInDarkScene)
        {
            next.Add(menuOff);
            return ("It dimmed only on the dark picture. That's how dynamic contrast (DCR) behaves, so it's probably a setting, not a fault.", next);
        }
        if (saw && Menu == MenuCheck.StayedBright)
        {
            next.Add("Turn HDR off in Windows, and try another video cable and port.");
            next.Add(menuOff);
            return ($"You saw {what}, but the monitor's own menu stayed bright. The backlight is probably fine: look at the picture signal or its settings.", next);
        }
        if (saw)
        {
            next.Add(menuOff);
            next.Add(swapPower);
            if (Menu == MenuCheck.NotChecked) next.Add("Open the monitor's own menu while it's happening. If the menu fades or flickers too, the PC and cable aren't the cause.");
            next.Add("If nothing changes, film it, note the serial number on the back, and send both with this report to the maker.");
            string kept = CanRead ? "its brightness setting didn't move" : "the monitor doesn't report its brightness";
            return Menu == MenuCheck.FadedToo
                ? ($"Likely a hardware fault in the monitor's backlight or power: you saw {what}, its own menu did it too, and {kept}.", next)
                : ($"Possibly a hardware fault in the monitor's backlight or power: you saw {what}, and {kept}.", next);
        }
        string? steps = StuckAt is { } stuck ? $"its brightness stayed at {Percent(stuck)}% whatever the PC asked for"
            : FailedSteps.Count > 0 ? "it didn't follow every brightness level" : null;
        if (StoppedEarly) next.Add("Run the test again and let it finish. The checks for fading come at the end.");
        if (steps != null)
        {
            next.Add("Check that brightness isn't locked by a picture mode, ECO or HDR.");
            next.Add("Test another monitor of the same model. If it does the same, that's how the model behaves, not a fault.");
        }
        if (StoppedEarly)
            return ("The test didn't finish, so it can't say whether the monitor is OK." + (steps != null ? $" So far, {steps}." : ""), next);
        if (steps != null) return ($"No fading or flicker seen, but {steps}.", next);
        next.Add("If the problem comes and goes, run the 10 minute test while it's happening.");
        return ("No problem showed up during this test.", next);
    }

    // ---------------------------------------------------------------- report
    static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss");
    static string PhaseName(TestPhase p) => p switch
    {
        TestPhase.Steps => "brightness steps", TestPhase.DarkScene => "dark scene", _ => "white screen",
    };

    public string ToText()
    {
        var sb = new StringBuilder();
        void Line(string s = "") => sb.AppendLine(s);
        var (headline, next) = Conclude();

        Line($"Z32 KVM monitor test, {Started:yyyy-MM-dd HH:mm}");
        Line();
        Line("RESULT");
        Line(headline);
        Line();
        Line("WHAT TO DO NEXT");
        foreach (var n in next) Line($"- {n}");
        Line();
        Line("MONITOR");
        Line($"{MonitorName}, {Connection}, {Mode}");
        if (ColorMode.Length > 0) Line($"Colour: {ColorMode}");
        if (UsageHours is { } h) Line($"Hours of use it reports: {h:N0}");
        if (Firmware != null) Line($"Firmware: {Firmware}");
        if (CompareName != null) Line($"Compared with: {CompareName}");
        if (NightMode) Line("Night mode was on, so white looked warm.");
        Line();
        Line("WHAT YOU SAW");
        if (SawBlack) Line("The screen was black.");
        Line($"Got darker: {(SawDarker ? "yes" : "no")}. Flickered: {(SawFlicker ? "yes" : "no")}.");
        if (CompareName != null) Line($"The comparison screen did it too: {(CompareToo ? "yes" : "no")}.");
        Line("Monitor's own menu: " + Menu switch
        {
            MenuCheck.FadedToo => "faded or flickered too.", MenuCheck.StayedBright => "stayed bright.", _ => "not checked.",
        });
        foreach (var m in Marks) Line($"  {Clock(m.Seconds)}  {(m.Flicker ? "flicker" : "darker")} ({PhaseName(m.Phase)})");
        if (Before.TryGetValue(MenuLock, out var locked) && (locked & 0xFF) == 1)
            Line("It says its own menu is locked, so its buttons may not open it. Try unlocking it in Menu… in Z32 KVM.");
        Line();
        Line("ECO AND AUTOMATIC DIMMING");
        foreach (var a in AutoDimmers()) Line($"- {a}");
        if (Before.TryGetValue(PictureMode, out var mode)) Line($"Picture mode: {PictureModeName(mode)}");
        if (Before.TryGetValue(LightSensor, out var sensor))
            Line("Ambient light sensor: " + (sensor & 0xFF) switch { 1 => "off", 2 => "on", var v => $"unknown ({v})" });
        if (!Before.ContainsKey(PictureMode) && !Before.ContainsKey(LightSensor))
            Line("The monitor doesn't tell the PC whether ECO, DCR or a light sensor is on.");
        Line("Check its own menu for ECO, DCR and auto brightness: not every monitor reports them.");
        if (ColorMode.Contains("capable, on")) Line("HDR is on. It can take over brightness, so turn it off in Windows and test again.");
        var changed = ChangedSettings();
        if (changed.Count > 0)
        {
            Line("Settings that changed during the test:");
            foreach (var (code, b, a) in changed) Line($"  {CodeName(code)}: {b} to {a}");
        }
        else if (After.Count > 0) Line("No other setting the monitor reports changed during the test.");
        Line();
        Line("BRIGHTNESS STEPS");
        if (Steps.Count == 0) Line("Not run: the monitor doesn't let the PC control its brightness, or the test was stopped.");
        foreach (var s in Steps)
            Line($"  {s.Percent,3}%  {StepResult(s)}");
        Line();
        Line("WHITE SCREEN WATCH");
        var watch = Watch.ToList();
        var read = watch.Where(s => s.Brightness != null).Select(s => s.Brightness!.Value).ToList();
        if (watch.Count == 0) Line("Not run: the test stopped before it.");
        else Line($"Ran {Clock(watch.Count > 0 ? watch[^1].Seconds - watch[0].Seconds : 0)} of {Clock(WatchSeconds)}{(StoppedEarly ? " (stopped early)" : "")}.");
        if (watch.Count > 0) Line($"Readings: {watch.Count}, missed: {watch.Count - read.Count}.");
        if (read.Count > 0) Line($"Brightness setting: lowest {Percent(read.Min())}%, highest {Percent(read.Max())}%.");
        if (Error != null) Line($"Error: {Error}");
        Line(Restore);
        Line();
        Line("Brightness here is the monitor's setting, not measured light. Only your eyes or a camera can show the real level.");
        Line();
        Line(After.Count > 0 ? "ALL SETTINGS THE MONITOR REPORTED (code: before, after)" : "ALL SETTINGS THE MONITOR REPORTED (before the test only)");
        foreach (var (code, b) in Before.OrderBy(x => x.Key))
            Line($"  {code:X2}: {b}{(After.Count == 0 ? "" : After.TryGetValue(code, out var a) ? $", {a}" : ", -")}  {CodeName(code)}");
        Line();
        Line("READINGS (time, stage, brightness, contrast)");
        foreach (var s in Samples)
            Line($"  {Clock(s.Seconds)}  {PhaseName(s.Phase)}  {s.Brightness?.ToString() ?? "-"}  {s.Contrast?.ToString() ?? "-"}");
        return sb.ToString();
    }
}
