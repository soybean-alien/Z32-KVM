// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Z32KVM;

/// <summary>One physical monitor that Windows is currently driving.</summary>
sealed class Monitor
{
    public required string GdiName { get; init; }        // \\.\DISPLAY4
    public required string InstanceKey { get; init; }    // SPT0CA8\5&1a2b3c4d&0&UID12345 (stable per port)
    public required Rectangle Bounds { get; init; }
    public required bool Primary { get; init; }
    public string Model { get; init; } = "Unknown monitor";
    public GpuPort? Port { get; init; }                  // which graphics-card connector it is plugged into
    public string PortShort => Port?.Short ?? "port ?";
    public IntPtr Handle { get; init; }                  // DDC/CI physical monitor handle (0 is a valid value)
    public bool HasHandle { get; init; }
    public string Caps { get; init; } = "";              // MCCS capabilities string
    public List<byte> Inputs { get; set; } = new();      // VCP 0x60 values listed in the capabilities string
    public bool InputsFromCaps { get; init; }            // false if the capabilities reply failed this scan
    public int CurrentInput { get; set; } = -1;

    // Read during the background scan so the window opens without waiting on DDC.
    public int BrightnessNow { get; set; } = -1;
    public int BrightnessMax { get; set; } = 100;
    public int ContrastNow { get; set; } = -1;
    public int ContrastMax { get; set; } = 100;
    public int PresetNow { get; set; } = -1;
    public bool PoweredOff { get; set; }                  // turned off from the app; skipped by polling
    public (int current, int[] options)? Scale { get; set; }
    public int Orientation { get; set; } = -1;
    public string Gsync { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Driver { get; set; } = "";

    /// <summary>Slow reads (brightness, contrast, preset, Windows display info). Run off the UI thread.</summary>
    public void ReadDetails()
    {
        if (Supports(Brightness) && TryGet(Brightness, out var b, out var bm)) { BrightnessNow = b; BrightnessMax = Math.Max(1, bm); }
        if (Supports(Contrast) && TryGet(Contrast, out var c, out var cm)) { ContrastNow = c; ContrastMax = Math.Max(1, cm); }
        if (Supports(ColorPreset) && TryGet(ColorPreset, out var p, out _)) PresetNow = p & 0xFF;
        Scale = DisplayModes.GetScale(GdiName);
        Orientation = DisplayModes.GetOrientation(GdiName);
        Gsync = Nvapi.GsyncText(GdiName) ?? "G-Sync unknown";
        Profile = DisplayInfo.ColorProfile(GdiName);
        Driver = Port != null ? DisplayInfo.DriverVersion(Port.AdapterFull) : "";
    }

    public string Name => $"{Model} #{DisplayNumber}";   // e.g. "Sceptre Z32 #1"
    public int DisplayNumber => int.TryParse(GdiName.Replace(@"\\.\DISPLAY", ""), out var n) ? n : 0;
    public bool HasDdc => HasHandle && (Inputs.Count > 0 || CurrentInput >= 0);
    public string ModeText => $"{Bounds.Width}×{Bounds.Height}" + (Port?.HzText is { Length: > 0 } hz ? $" @ {hz}" : "");

    // MCCS feature codes used by the app.
    public const byte Brightness = 0x10, Contrast = 0x12, ColorPreset = 0x14,
                      RedGain = 0x16, GreenGain = 0x18, BlueGain = 0x1A, InputSelect = 0x60, Power = 0xD6;

    /// <summary>True when the capabilities string lists the code (or caps were unreadable: try anyway).</summary>
    public bool Supports(byte code)
    {
        if (Caps.Length == 0) return true;
        int v = Caps.IndexOf("vcp(", StringComparison.OrdinalIgnoreCase);
        if (v < 0) return true;
        return Regex.IsMatch(Caps[v..], $@"(?<![0-9A-Fa-f]){code:X2}(?![0-9A-Fa-f])");
    }

    /// <summary>Values the capabilities string lists for a code, e.g. 14(01 05 06 08 0B).</summary>
    public List<byte> ValuesFor(byte code)
    {
        var m = Regex.Match(Caps, $@"(?<![0-9A-Fa-f]){code:X2}\s*\(([0-9A-Fa-f\s]*)\)");
        return m.Success
            ? m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => Convert.ToByte(s, 16)).ToList()
            : new();
    }

    /// <summary>Every feature code in the capabilities string's vcp(...) group, without the nested value lists.</summary>
    public List<byte> ListedCodes()
    {
        var codes = new List<byte>();
        int start = Caps.IndexOf("vcp(", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return codes;
        int i = start + 4, end = i;
        for (int depth = 1; end < Caps.Length; end++)
        {
            if (Caps[end] == '(') depth++;
            else if (Caps[end] == ')' && --depth == 0) break;
        }
        var top = Regex.Replace(Caps[i..end], @"\([^)]*\)", " ");
        foreach (Match m in Regex.Matches(top, "[0-9A-Fa-f]{2}")) codes.Add(Convert.ToByte(m.Value, 16));
        return codes.Distinct().ToList();
    }

    readonly object _bus = new();   // one DDC transaction at a time per monitor (UI, timers and hotkeys share it)

    // DDC/CI over the monitor's I2C line drops replies now and then, so every call gets a few tries.
    public bool TryGet(byte code, out int current, out int maximum)
    {
        current = maximum = -1;
        if (!HasHandle) return false;
        lock (_bus)
            for (int i = 0; i < 4; i++)
            {
                if (Native.GetVCPFeatureAndVCPFeatureReply(Handle, code, IntPtr.Zero, out var cur, out var max))
                {
                    current = (int)cur; maximum = (int)max;
                    return true;
                }
                Thread.Sleep(60);
            }
        return false;
    }

    public bool TrySet(byte code, int value)
    {
        if (!HasHandle) return false;
        lock (_bus)
            for (int i = 0; i < 3; i++)
            {
                if (Native.SetVCPFeature(Handle, code, (uint)value)) return true;
                Thread.Sleep(80);
            }
        return false;
    }

    public bool ReadInput()
    {
        if (!TryGet(InputSelect, out var cur, out _)) return false;
        CurrentInput = cur & 0xFF;
        return true;
    }

    public bool SetInput(byte value)
    {
        if (!TrySet(InputSelect, value)) return false;
        CurrentInput = value;
        return true;
    }
}

static class MonitorScanner
{
    static readonly List<IntPtr> OpenHandles = new();

    public static readonly StringBuilder Log = new();

    public static List<Monitor> Scan()
    {
        Release();
        Log.Clear().AppendLine($"Scan {DateTime.Now:MM/dd/yyyy HH:mm:ss}");
        var list = new List<Monitor>();
        var ports = GpuPorts.Read();
        foreach (var line in GpuPorts.Log) Log.AppendLine(line);
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (!Native.GetMonitorInfo(hMon, ref mi)) return true;

            var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            Native.EnumDisplayDevices(mi.Device, 0, ref dd, Native.EDD_GET_DEVICE_INTERFACE_NAME);
            var key = InstanceFromInterface(dd.DeviceID) ?? mi.Device;
            var model = ReadEdidName(key);

            IntPtr handle = IntPtr.Zero; bool hasHandle = false;
            var inputs = new List<byte>();
            var caps = "";
            if (Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out var n) && n > 0)
            {
                var pm = new Native.PHYSICAL_MONITOR[n];
                if (Native.GetPhysicalMonitorsFromHMONITOR(hMon, n, pm))
                {
                    foreach (var p in pm) OpenHandles.Add(p.Handle);
                    handle = pm[0].Handle; hasHandle = true;
                    caps = ReadCaps(handle);
                    inputs = ParseInputs(caps);
                }
            }

            var r = mi.Monitor;
            var m = new Monitor
            {
                GdiName = mi.Device,
                InstanceKey = key,
                Bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom),
                Primary = (mi.Flags & 1) != 0,
                Model = model,
                Port = ports.GetValueOrDefault(mi.Device),
                Handle = handle,
                HasHandle = hasHandle,
                Inputs = inputs,
                InputsFromCaps = inputs.Count > 0,
                Caps = caps,
            };
            m.ReadInput();
            m.ReadDetails();
            list.Add(m);
            Log.AppendLine($"{mi.Device} {key} handle={hasHandle}:{handle} caps={inputs.Count} input={m.CurrentInput} " +
                           $"bright={m.BrightnessNow}/{m.BrightnessMax} contrast={m.ContrastNow} preset={m.PresetNow} " +
                           $"scale={m.Scale?.current} orient={m.Orientation} {m.Port?.HzText} {m.Port?.ColorMode} | {m.Gsync} | {m.Profile} | {m.Driver}");
            return true;
        }, IntPtr.Zero);

        return ByPosition(list);
    }

    /// <summary>Windows layout reading order: top row left to right, then the next row down.</summary>
    public static List<Monitor> ByPosition(IEnumerable<Monitor> monitors)
    {
        var rows = new List<List<Monitor>>();
        foreach (var m in monitors.OrderBy(x => x.Bounds.Top + x.Bounds.Height / 2))
        {
            // Same row when its middle is above the bottom edge of the row's first display.
            var row = rows.LastOrDefault();
            if (row != null && m.Bounds.Top + m.Bounds.Height / 2 < row[0].Bounds.Bottom) row.Add(m);
            else rows.Add(new List<Monitor> { m });
        }
        return rows.SelectMany(r => r.OrderBy(x => x.Bounds.Left)).ToList();
    }

    public static void Release()
    {
        foreach (var h in OpenHandles) Native.DestroyPhysicalMonitor(h);
        OpenHandles.Clear();
    }

    // \\?\DISPLAY#SPT0CA8#5&1a2b3c4d&0&UID12345#{guid}  ->  SPT0CA8\5&1a2b3c4d&0&UID12345
    static string? InstanceFromInterface(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var parts = id.Split('#');
        return parts.Length >= 3 ? $"{parts[1]}\\{parts[2]}" : null;
    }

    static string ReadEdidName(string instanceKey)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{instanceKey}\Device Parameters");
            if (k?.GetValue("EDID") is not byte[] e || e.Length < 128) return "Unknown monitor";
            string? name = null;
            for (int i = 54; i <= 108; i += 18)
            {
                if (e[i] != 0 || e[i + 1] != 0) continue;           // not a display descriptor
                var text = Encoding.ASCII.GetString(e, i + 5, 13).Split('\n')[0].Trim();
                if (e[i + 3] == 0xFC) name = text;
            }
            return name ?? instanceKey.Split('\\')[0];
        }
        catch { return "Unknown monitor"; }
    }

    static string ReadCaps(IntPtr h)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (Native.GetCapabilitiesStringLength(h, out var len) && len > 0)
            {
                var sb = new StringBuilder((int)len);
                if (Native.CapabilitiesRequestAndCapabilitiesReply(h, sb, len)) return sb.ToString();
            }
            Thread.Sleep(200);
        }
        return "";
    }

    // Pull the value list out of "vcp(... 60(01 03 04 0F 10 11 12) ...)".
    static List<byte> ParseInputs(string caps)
    {
        var m = Regex.Match(caps, @"(?<![0-9A-Fa-f])60\s*\(([0-9A-Fa-f\s]*)\)");
        if (!m.Success) return new();
        return m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => Convert.ToByte(s, 16)).Distinct().ToList();
    }

    public static string DefaultInputName(int code) => code switch
    {
        0x01 => "VGA",
        0x03 => "DVI 1",
        0x04 => "DVI 2",
        0x0F => "DisplayPort 1",
        0x10 => "DisplayPort 2 / USB-C",
        0x11 => "HDMI 1",
        0x12 => "HDMI 2",
        0x1B => "USB-C",
        _ => $"Input 0x{code:X2}",
    };
}
