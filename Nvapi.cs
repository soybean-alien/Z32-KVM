// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;

namespace Z32KVM;

/// <summary>G-Sync (VRR) state per display from NVIDIA's driver API. Returns null on non-NVIDIA systems.</summary>
static class Nvapi
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitializeFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int DisplayIdByNameFn(string name, out uint displayId);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetVrrInfoFn(uint displayId, ref VRR_INFO info);

    [StructLayout(LayoutKind.Sequential)]
    struct VRR_INFO
    {
        public uint Version;
        public uint Flags;               // bit0 enabled, bit1 possible, bit2 requested, bit3 indicator, bit4 in VRR mode
        public uint R0, R1, R2, R3;
    }

    static bool? _ready;
    static DisplayIdByNameFn? _displayId;
    static GetVrrInfoFn? _vrr;

    static bool Ready()
    {
        if (_ready is { } r) return r;
        try
        {
            var init = Marshal.GetDelegateForFunctionPointer<InitializeFn>(QueryInterface(0x0150E828));
            if (init() != 0) return (_ready = false).Value;
            var p1 = QueryInterface(0xAE457190);   // NvAPI_DISP_GetDisplayIdByDisplayName
            var p2 = QueryInterface(0xDF8FDA57);   // NvAPI_Disp_GetVRRInfo
            if (p1 == IntPtr.Zero || p2 == IntPtr.Zero) return (_ready = false).Value;
            _displayId = Marshal.GetDelegateForFunctionPointer<DisplayIdByNameFn>(p1);
            _vrr = Marshal.GetDelegateForFunctionPointer<GetVrrInfoFn>(p2);
            return (_ready = true).Value;
        }
        catch { return (_ready = false).Value; }
    }

    /// <summary>"G-Sync on", "G-Sync capable, off", "No G-Sync", or null when NVAPI can't tell.</summary>
    public static string? GsyncText(string gdiName)
    {
        try
        {
            if (!Ready() || _displayId!(gdiName, out var id) != 0) return null;
            var info = new VRR_INFO { Version = (uint)Marshal.SizeOf<VRR_INFO>() | (1u << 16) };
            if (_vrr!(id, ref info) != 0) return null;
            bool enabled = (info.Flags & 1) != 0, possible = (info.Flags & 2) != 0;
            return enabled ? "G-Sync on" : possible ? "G-Sync capable, off" : "No G-Sync";
        }
        catch { return null; }
    }
}
