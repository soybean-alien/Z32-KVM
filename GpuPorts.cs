// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;

namespace Z32KVM;

/// <summary>Which graphics-card connector each display is plugged into, from the Windows display config.</summary>
sealed record GpuPort(string Gpu, string Kind, uint ConnectorInstance, int Number, double Hz, string AdapterFull, string ColorMode)
{
    public string Short => $"{(Kind == "DisplayPort" ? "DP" : Kind)} {Number}";
    public string Long => $"{Kind} port {Number} on {Gpu}";
    public string HzText => Hz <= 0 ? "" : Math.Abs(Hz - Math.Round(Hz)) < 0.05 ? $"{Math.Round(Hz)} Hz" : $"{Hz:0.##} Hz";
}

static class GpuPorts
{
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_SOURCE { public LUID AdapterId; public uint Id; public uint ModeInfoIdx; public uint StatusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_TARGET
    {
        public LUID AdapterId; public uint Id; public uint ModeInfoIdx; public uint OutputTechnology;
        public uint Rotation; public uint Scaling; public uint RefreshNum, RefreshDen; public uint ScanLineOrdering;
        public int TargetAvailable; public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PATH_INFO { public PATH_SOURCE Source; public PATH_TARGET Target; public uint Flags; }

    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE_INFO { public uint InfoType; }

    [StructLayout(LayoutKind.Sequential)]
    struct HEADER { public uint Type; public uint Size; public LUID AdapterId; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SOURCE_NAME { public HEADER Header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TARGET_NAME
    {
        public HEADER Header; public uint Flags; public uint OutputTechnology;
        public ushort EdidManufactureId; public ushort EdidProductCodeId; public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths,
                                                                   ref uint numModes, [Out] MODE_INFO[] modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME req);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME req);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref ADVANCED_COLOR req);

    [StructLayout(LayoutKind.Sequential)]
    struct ADVANCED_COLOR { public HEADER Header; public uint Flags; public uint ColorEncoding; public uint BitsPerColorChannel; }

    const uint QDC_ONLY_ACTIVE_PATHS = 2;

    public static readonly List<string> Log = new();

    /// <summary>Maps \\.\DISPLAYn to the GPU connector it uses.</summary>
    public static Dictionary<string, GpuPort> Read()
    {
        Log.Clear();
        var raw = new List<(string gdi, string gpu, uint tech, uint instance, double hz, string full, string color)>();
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return new();
            var paths = new PATH_INFO[np];
            var modes = new MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return new();

            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var src = new SOURCE_NAME
                {
                    Header = new HEADER { Type = 1, Size = (uint)Marshal.SizeOf<SOURCE_NAME>(), AdapterId = p.Source.AdapterId, Id = p.Source.Id },
                };
                var tgt = new TARGET_NAME
                {
                    Header = new HEADER { Type = 2, Size = (uint)Marshal.SizeOf<TARGET_NAME>(), AdapterId = p.Target.AdapterId, Id = p.Target.Id },
                };
                if (DisplayConfigGetDeviceInfo(ref src) != 0 || DisplayConfigGetDeviceInfo(ref tgt) != 0) continue;
                double hz = p.Target.RefreshDen == 0 ? 0 : (double)p.Target.RefreshNum / p.Target.RefreshDen;
                var ac = new ADVANCED_COLOR
                {
                    Header = new HEADER { Type = 9, Size = (uint)Marshal.SizeOf<ADVANCED_COLOR>(), AdapterId = p.Target.AdapterId, Id = p.Target.Id },
                };
                string color = "";
                if (DisplayConfigGetDeviceInfo(ref ac) == 0)
                {
                    bool supported = (ac.Flags & 1) != 0, enabled = (ac.Flags & 2) != 0;
                    color = (enabled ? "HDR capable, on" : supported ? "HDR capable, off" : "No HDR") + (ac.BitsPerColorChannel > 0 ? $" · {ac.BitsPerColorChannel}-bit" : "");
                }
                var full = AdapterName(src.GdiName, full: true);
                raw.Add((src.GdiName, AdapterName(src.GdiName), tgt.OutputTechnology, tgt.ConnectorInstance, hz, full, color));
                Log.Add($"{src.GdiName} tech={tgt.OutputTechnology} connector={tgt.ConnectorInstance} target={p.Target.Id} {tgt.FriendlyName}");
            }
        }
        catch (Exception ex) { Log.Add("GPU port lookup failed: " + ex.Message); }

        // Number ports per GPU and connector type, 1-based, whatever base the driver uses.
        var result = new Dictionary<string, GpuPort>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in raw)
        {
            uint lowest = raw.Where(o => o.gpu == r.gpu && o.tech == r.tech).Min(o => o.instance);
            result[r.gdi] = new GpuPort(r.gpu, KindName(r.tech), r.instance, lowest == 0 ? (int)r.instance + 1 : (int)r.instance, r.hz, r.full, r.color);
        }
        return result;
    }

    static string KindName(uint tech) => tech switch
    {
        0 => "VGA",
        4 => "DVI",
        5 => "HDMI",
        10 or 11 => "DisplayPort",
        12 or 13 => "UDI",
        15 => "Miracast",
        16 => "USB/indirect",
        _ => $"Output {tech}",
    };

    static string AdapterName(string gdi, bool full = false)
    {
        var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
        for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            if (string.Equals(dd.DeviceName, gdi, StringComparison.OrdinalIgnoreCase))
                return full ? dd.DeviceString.Trim() : dd.DeviceString.Replace("NVIDIA GeForce ", "").Trim();
            dd.cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>();
        }
        return "GPU";
    }
}
