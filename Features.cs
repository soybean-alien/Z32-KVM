// Z32 KVM by soybean_alien
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Z32KVM;

/// <summary>Scenes, night mode, evening dim and power. All DDC work here is blocking: call off the UI thread.</summary>
static class Features
{
    public static string PresetName(int code) => code switch
    {
        0x01 => "sRGB",
        0x02 => "Native",
        0x03 => "4000 K",
        0x04 => "5000 K",
        0x05 => "6500 K",
        0x06 => "7500 K",
        0x07 => "8200 K",
        0x08 => "9300 K",
        0x09 => "10000 K",
        0x0A => "11500 K",
        0x0B => "User 1",
        0x0C => "User 2",
        0x0D => "User 3",
        _ => $"Preset 0x{code:X2}",
    };

    /// <summary>Sets every monitor named in the scene. Returns how many switched and which were missing.</summary>
    public static (int done, List<string> missing) ApplyScene(Scene scene, IReadOnlyList<Monitor> monitors)
    {
        int done = 0;
        var missing = new List<string>();
        foreach (var (key, input) in scene.Inputs)
        {
            var m = monitors.FirstOrDefault(x => x.InstanceKey == key && x.HasDdc);
            if (m == null) { missing.Add(key); continue; }
            if (m.CurrentInput == input || m.SetInput((byte)input)) done++;
        }
        return (done, missing);
    }

    // ---------------------------------------------------------------- night mode
    /// <summary>Warm colour: switch to the user preset and pull green and blue down. The day colour is saved first.</summary>
    public static void NightOn(AppSettings settings, IReadOnlyList<Monitor> monitors)
    {
        foreach (var m in monitors.Where(CanTint))
        {
            var s = settings.For(m);
            if (s.DayColor == null &&
                m.TryGet(Monitor.ColorPreset, out var preset, out _) &&
                m.TryGet(Monitor.RedGain, out var r, out _) &&
                m.TryGet(Monitor.GreenGain, out var g, out _) &&
                m.TryGet(Monitor.BlueGain, out var b, out _))
                s.DayColor = new[] { preset & 0xFF, r, g, b };
            if (s.DayColor == null) continue;
            var user = m.ValuesFor(Monitor.ColorPreset).Contains(0x0B) ? 0x0B : -1;
            if (user > 0) m.TrySet(Monitor.ColorPreset, user);
            m.TrySet(Monitor.RedGain, s.DayColor[1]);
            m.TrySet(Monitor.GreenGain, (int)Math.Round(s.DayColor[2] * 0.80));
            m.TrySet(Monitor.BlueGain, (int)Math.Round(s.DayColor[3] * 0.58));
            if (user > 0) m.PresetNow = user;
        }
        settings.NightMode = true;
        settings.Save();
    }

    public static void NightOff(AppSettings settings, IReadOnlyList<Monitor> monitors)
    {
        foreach (var m in monitors.Where(CanTint))
        {
            var s = settings.For(m);
            if (s.DayColor is not { Length: 4 } day) continue;
            m.TrySet(Monitor.RedGain, day[1]);
            m.TrySet(Monitor.GreenGain, day[2]);
            m.TrySet(Monitor.BlueGain, day[3]);
            m.TrySet(Monitor.ColorPreset, day[0]);
            m.PresetNow = day[0];
            s.DayColor = null;
        }
        settings.NightMode = false;
        settings.Save();
    }

    static bool CanTint(Monitor m) =>
        m.HasDdc && !m.PoweredOff && m.Supports(Monitor.RedGain) && m.Supports(Monitor.GreenGain) && m.Supports(Monitor.BlueGain);

    // ---------------------------------------------------------------- evening dim
    public static bool InDimWindow(DimSettings d, DateTime now)
    {
        if (!TimeSpan.TryParse(d.Start, out var start) || !TimeSpan.TryParse(d.End, out var end)) return false;
        var t = now.TimeOfDay;
        return start <= end ? t >= start && t < end : t >= start || t < end;
    }

    /// <summary>Dims at the start time and restores each monitor's own brightness at the end time.</summary>
    public static bool DimTick(AppSettings settings, IReadOnlyList<Monitor> monitors, DateTime now)
    {
        var d = settings.Dim;
        bool want = d.Enabled && InDimWindow(d, now);
        if (want == d.Active) return false;
        foreach (var m in monitors.Where(x => x.HasDdc && !x.PoweredOff && x.Supports(Monitor.Brightness)))
        {
            var s = settings.For(m);
            if (want)
            {
                if (m.TryGet(Monitor.Brightness, out var cur, out var max))
                {
                    s.DayBrightness = cur;
                    int level = (int)Math.Round(d.Level / 100.0 * Math.Max(1, max));
                    if (level < cur && m.TrySet(Monitor.Brightness, level)) m.BrightnessNow = level;
                }
            }
            else if (s.DayBrightness is { } day)
            {
                if (m.TrySet(Monitor.Brightness, day)) m.BrightnessNow = day;
                s.DayBrightness = null;
            }
        }
        d.Active = want;
        settings.Save();
        return true;
    }

    // ---------------------------------------------------------------- power
    public static bool PowerOff(Monitor m)
    {
        if (!m.TrySet(Monitor.Power, 4)) return false;   // 4 = off (standby); the power button or "Turn on" wakes it
        m.PoweredOff = true;
        return true;
    }

    public static bool PowerOn(Monitor m)
    {
        if (!m.TrySet(Monitor.Power, 1)) return false;
        m.PoweredOff = false;
        return true;
    }

    // ---------------------------------------------------------------- tray icon with inputs
    public static Color InputColor(int code) => code switch
    {
        0x0F => Color.FromArgb(196, 168, 255),   // DP 1: lilac
        0x10 => Color.FromArgb(56, 189, 248),    // DP 2 / USB-C: sky blue
        0x11 => Color.FromArgb(74, 222, 128),    // HDMI 1: green
        0x12 => Color.FromArgb(251, 191, 36),    // HDMI 2: amber
        _ => Color.FromArgb(120, 120, 130),
    };

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

    /// <summary>A small dark tile with one coloured bar per monitor (left to right as in Windows).</summary>
    public static Icon InputsIcon(Size size, IReadOnlyList<Monitor> ordered)
    {
        using var bmp = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = size.Width, h = size.Height, r = w * 0.22f;
            using (var tile = new GraphicsPath())
            {
                tile.AddArc(0, 0, r * 2, r * 2, 180, 90);
                tile.AddArc(w - r * 2 - 1, 0, r * 2, r * 2, 270, 90);
                tile.AddArc(w - r * 2 - 1, h - r * 2 - 1, r * 2, r * 2, 0, 90);
                tile.AddArc(0, h - r * 2 - 1, r * 2, r * 2, 90, 90);
                tile.CloseFigure();
                using var bg = new SolidBrush(Color.FromArgb(24, 24, 28));
                g.FillPath(bg, tile);
            }
            int n = Math.Max(1, ordered.Count);
            float pad = w * 0.14f, gap = w * 0.08f;
            float bw = (w - 2 * pad - gap * (n - 1)) / n;
            for (int i = 0; i < ordered.Count; i++)
            {
                var m = ordered[i];
                var color = m.PoweredOff ? Color.FromArgb(60, 60, 66) : InputColor(m.CurrentInput);
                using var br = new SolidBrush(color);
                g.FillRectangle(br, pad + i * (bw + gap), h * 0.2f, bw, h * 0.6f);
            }
        }
        var handle = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }   // the app runs 24/7: never leak icon handles
    }
}
