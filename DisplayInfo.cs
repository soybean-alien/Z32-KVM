// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Z32KVM;

/// <summary>Colour profile and graphics driver details shown (in-app only) on each card.</summary>
static class DisplayInfo
{
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    static extern bool WcsGetDefaultColorProfileSize(int scope, string device, int type, int subtype, uint id, out uint size);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    static extern bool WcsGetDefaultColorProfile(int scope, string device, int type, int subtype, uint id, uint size, StringBuilder name);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    static extern bool WcsGetUsePerUserProfiles(string device, uint deviceClass, out bool usePerUser);

    const uint CLASS_MONITOR = 0x6D6E7472;   // 'mntr'
    const int CPT_ICC = 1, CPST_NONE = 4, SCOPE_SYSTEM = 0, SCOPE_USER = 1;

    /// <summary>ICC profile Windows applies to the monitor, or the sRGB default when none is assigned.</summary>
    public static string ColorProfile(string gdiName)
    {
        try
        {
            var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (!Native.EnumDisplayDevices(gdiName, 0, ref dd, 0)) return "unknown";
            WcsGetUsePerUserProfiles(dd.DeviceID, CLASS_MONITOR, out var perUser);
            int scope = perUser ? SCOPE_USER : SCOPE_SYSTEM;
            if (WcsGetDefaultColorProfileSize(scope, dd.DeviceID, CPT_ICC, CPST_NONE, 0, out var size) && size > 0)
            {
                var sb = new StringBuilder((int)size / 2 + 1);
                if (WcsGetDefaultColorProfile(scope, dd.DeviceID, CPT_ICC, CPST_NONE, 0, size, sb) && sb.Length > 0)
                    return Path.GetFileNameWithoutExtension(sb.ToString());
            }
            return "sRGB (Windows default)";
        }
        catch { return "unknown"; }
    }

    static readonly Dictionary<string, string> DriverCache = new();

    /// <summary>"NVIDIA 621.40 (32.0.16.2140)" for the adapter named like "NVIDIA GeForce RTX 5080".</summary>
    public static string DriverVersion(string adapterName)
    {
        if (DriverCache.TryGetValue(adapterName, out var cached)) return cached;
        string result = "unknown";
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = cls!.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is not string desc || k.GetValue("DriverVersion") is not string ver) continue;
                if (!desc.Contains(adapterName, StringComparison.OrdinalIgnoreCase) &&
                    !adapterName.Contains(desc, StringComparison.OrdinalIgnoreCase)) continue;
                result = desc.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase) && NvidiaVersion(ver) is { } nv
                    ? $"NVIDIA {nv} ({ver})" : ver;
                break;
            }
        }
        catch { }
        return DriverCache[adapterName] = result;
    }

    // Windows version 32.0.16.2140 -> NVIDIA's own 621.40 (last five digits of the last two groups).
    static string? NvidiaVersion(string ver)
    {
        var parts = ver.Split('.');
        if (parts.Length != 4) return null;
        var digits = parts[2] + parts[3].PadLeft(4, '0');
        if (digits.Length < 5) return null;
        var last5 = digits[^5..];
        return $"{last5[..3]}.{last5[3..]}";
    }
}
