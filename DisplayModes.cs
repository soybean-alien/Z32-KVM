// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;

namespace Z32KVM;

/// <summary>Windows display scale (the Settings app's percentage) and orientation, per display.</summary>
static class DisplayModes
{
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct HEADER { public uint Type; public uint Size; public LUID AdapterId; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct SCALE_GET { public HEADER Header; public int Min, Cur, Max; }
    [StructLayout(LayoutKind.Sequential)] struct SCALE_SET { public HEADER Header; public int Rel; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SOURCE_NAME { public HEADER Header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName; }

    [StructLayout(LayoutKind.Sequential)] struct PATH_SOURCE { public LUID AdapterId; public uint Id; public uint ModeInfoIdx; public uint StatusFlags; }
    [StructLayout(LayoutKind.Sequential, Size = 48)] struct PATH_TARGET { public LUID AdapterId; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct PATH_INFO { public PATH_SOURCE Source; public PATH_TARGET Target; public uint Flags; }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE_INFO { public uint InfoType; }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint np, [Out] PATH_INFO[] paths, ref uint nm, [Out] MODE_INFO[] modes, IntPtr topo);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME req);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SCALE_GET req);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SCALE_SET req);

    // The steps the Settings app offers; scale values are relative to the display's recommended step.
    static readonly int[] Steps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    static bool FindSource(string gdi, out LUID adapter, out uint id)
    {
        adapter = default; id = 0;
        if (GetDisplayConfigBufferSizes(2, out var np, out var nm) != 0) return false;
        var paths = new PATH_INFO[np]; var modes = new MODE_INFO[nm];
        if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return false;
        for (int i = 0; i < np; i++)
        {
            var src = new SOURCE_NAME
            {
                Header = new HEADER { Type = 1, Size = (uint)Marshal.SizeOf<SOURCE_NAME>(), AdapterId = paths[i].Source.AdapterId, Id = paths[i].Source.Id },
            };
            if (DisplayConfigGetDeviceInfo(ref src) == 0 && string.Equals(src.GdiName, gdi, StringComparison.OrdinalIgnoreCase))
            {
                adapter = paths[i].Source.AdapterId; id = paths[i].Source.Id;
                return true;
            }
        }
        return false;
    }

    /// <summary>Current scale percentage and the percentages Windows allows for this display.</summary>
    public static (int current, int[] options)? GetScale(string gdi)
    {
        try
        {
            if (!FindSource(gdi, out var adapter, out var id)) return null;
            var g = new SCALE_GET { Header = new HEADER { Type = unchecked((uint)-3), Size = (uint)Marshal.SizeOf<SCALE_GET>(), AdapterId = adapter, Id = id } };
            if (DisplayConfigGetDeviceInfo(ref g) != 0) return null;
            int rec = Math.Abs(g.Min);
            int cur = Math.Clamp(rec + g.Cur, 0, Steps.Length - 1);
            int hi = Math.Clamp(rec + g.Max, 0, Steps.Length - 1);
            return (Steps[cur], Steps[..(hi + 1)]);
        }
        catch { return null; }
    }

    public static bool SetScale(string gdi, int percent)
    {
        try
        {
            if (!FindSource(gdi, out var adapter, out var id)) return false;
            var g = new SCALE_GET { Header = new HEADER { Type = unchecked((uint)-3), Size = (uint)Marshal.SizeOf<SCALE_GET>(), AdapterId = adapter, Id = id } };
            if (DisplayConfigGetDeviceInfo(ref g) != 0) return false;
            int target = Array.IndexOf(Steps, percent);
            if (target < 0) return false;
            var s = new SCALE_SET { Header = new HEADER { Type = unchecked((uint)-4), Size = (uint)Marshal.SizeOf<SCALE_SET>(), AdapterId = adapter, Id = id }, Rel = target - Math.Abs(g.Min) };
            return DisplayConfigSetDeviceInfo(ref s) == 0;
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- orientation
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);

    public static readonly string[] OrientationNames = { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" };

    public static int GetOrientation(string gdi)
    {
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(gdi, -1, ref dm) ? dm.dmDisplayOrientation : -1;
    }

    /// <summary>0 landscape, 1 portrait (90°), 2 landscape flipped, 3 portrait flipped.</summary>
    public static bool SetOrientation(string gdi, int orientation)
    {
        var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettings(gdi, -1, ref dm)) return false;
        bool wasTall = dm.dmDisplayOrientation % 2 == 1, nowTall = orientation % 2 == 1;
        if (wasTall != nowTall) (dm.dmPelsWidth, dm.dmPelsHeight) = (dm.dmPelsHeight, dm.dmPelsWidth);
        dm.dmDisplayOrientation = orientation;
        dm.dmFields = 0x80 | 0x80000 | 0x100000;   // orientation, width, height
        return ChangeDisplaySettingsEx(gdi, ref dm, IntPtr.Zero, 1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero) == 0;
    }

    // ---------------------------------------------------------------- layout alignment
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);

    /// <summary>
    /// New positions that make nearly-touching screens touch exactly and line up nearly-aligned edges,
    /// so the mouse crosses every shared edge. The main display stays put. Every other screen snaps against
    /// its neighbours, over and over until nothing moves, so screens that depend on each other settle together.
    /// Only screens that move are returned.
    /// </summary>
    public static Dictionary<string, Point> AlignedPositions(IReadOnlyList<(string Gdi, Rectangle Bounds, bool Primary)> screens, int tolerance = 120)
    {
        if (!screens.Any(s => s.Primary)) return new();
        var rects = screens.ToDictionary(s => s.Gdi, s => s.Bounds);
        var primary = screens.First(s => s.Primary).Bounds;

        static int Gap(Rectangle a, Rectangle b) =>
            Math.Max(0, Math.Max(a.Left - b.Right, b.Left - a.Right)) + Math.Max(0, Math.Max(a.Top - b.Bottom, b.Top - a.Bottom));
        // Edges count as shared only with real overlap, not a corner or a sliver.
        bool SideBySide(Rectangle a, Rectangle b) => Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > tolerance;
        bool Stacked(Rectangle a, Rectangle b) => Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > tolerance;

        var order = screens.Where(s => !s.Primary).OrderBy(s => Gap(s.Bounds, primary)).Select(s => s.Gdi).ToList();
        for (int pass = 0; pass < 8; pass++)
        {
            bool changed = false;
            foreach (var gdi in order)
            {
                var r = rects[gdi];
                var others = rects.Where(kv => kv.Key != gdi).Select(kv => kv.Value).ToList();

                // 1. Close the gap (or overlap) to the nearest neighbour on each axis.
                int? dx = null, dy = null;
                foreach (var p in others)
                {
                    if (SideBySide(r, p))
                        foreach (var d in new[] { p.Left - r.Right, p.Right - r.Left })
                            if (Math.Abs(d) <= tolerance && (dx == null || Math.Abs(d) < Math.Abs(dx.Value))) dx = d;
                    if (Stacked(r, p))
                        foreach (var d in new[] { p.Top - r.Bottom, p.Bottom - r.Top })
                            if (Math.Abs(d) <= tolerance && (dy == null || Math.Abs(d) < Math.Abs(dy.Value))) dy = d;
                }
                r.Offset(dx ?? 0, dy ?? 0);

                // 2. Line up nearly-matching edges with the screens it touches (the main display first).
                foreach (var p in others.OrderByDescending(o => o == primary))
                {
                    if ((r.Bottom == p.Top || r.Top == p.Bottom) && Stacked(r, p))
                    {
                        if (Math.Abs(r.Left - p.Left) <= tolerance) r.X = p.Left;
                        else if (Math.Abs(r.Right - p.Right) <= tolerance) r.X = p.Right - r.Width;
                    }
                    if ((r.Right == p.Left || r.Left == p.Right) && SideBySide(r, p))
                    {
                        if (Math.Abs(r.Top - p.Top) <= tolerance) r.Y = p.Top;
                        else if (Math.Abs(r.Bottom - p.Bottom) <= tolerance) r.Y = p.Bottom - r.Height;
                    }
                }

                if (r != rects[gdi]) { rects[gdi] = r; changed = true; }
            }
            if (!changed) break;
        }
        return screens.Where(s => rects[s.Gdi].Location != s.Bounds.Location)
                      .ToDictionary(s => s.Gdi, s => rects[s.Gdi].Location);
    }

    /// <summary>Moves screens in the Windows layout (desktop pixels) and applies it all at once.</summary>
    public static bool SetPositions(IReadOnlyDictionary<string, Point> positions)
    {
        bool ok = true;
        foreach (var (gdi, pos) in positions)
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (!EnumDisplaySettings(gdi, -1, ref dm)) { ok = false; continue; }
            dm.dmPositionX = pos.X; dm.dmPositionY = pos.Y;
            dm.dmFields = 0x20;   // DM_POSITION
            ok &= ChangeDisplaySettingsEx(gdi, ref dm, IntPtr.Zero, 0x10000001 /* UPDATEREGISTRY | NORESET */, IntPtr.Zero) == 0;
        }
        return ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero) == 0 && ok;   // apply
    }
}
