using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MacroPedal;

/// <summary>Raw HID access (SetupAPI + hid.dll) and keyboard/mouse injection (SendInput).</summary>
static class Native
{
    // ---------- HID ----------
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid Guid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pp);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, out HIDP_CAPS caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevsW(ref Guid g, string? enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int needed, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);

    public sealed class HidHandle : IDisposable
    {
        internal SafeFileHandle H = null!;
        public int ReportLength;
        public int Read(byte[] buf) => ReadFile(H, buf, buf.Length, out var n, IntPtr.Zero) ? n : -1;
        public void Dispose() { CancelIoEx(H, IntPtr.Zero); H.Dispose(); }
    }

    static IEnumerable<string> HidPaths()
    {
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevsW(ref g, null, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == (IntPtr)(-1)) yield break;
        try
        {
            for (int i = 0; ; i++)
            {
                var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) yield break;
                SetupDiGetDeviceInterfaceDetailW(set, ref d, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref d, buf, need, out _, IntPtr.Zero))
                        yield return Marshal.PtrToStringUni(buf + 4)!;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    /// <summary>Open the joystick-usage (page 0x01) interface of the given VID/PID, or null if absent.</summary>
    public static HidHandle? OpenPedals(ushort vid, ushort pid)
    {
        string tag = $"vid_{vid:x4}&pid_{pid:x4}";
        foreach (var path in HidPaths())
        {
            if (!path.Contains(tag, StringComparison.OrdinalIgnoreCase)) continue;
            var h = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); // read, shared
            if (h.IsInvalid) continue;
            if (HidD_GetPreparsedData(h, out var pp))
            {
                HidP_GetCaps(pp, out var caps);
                HidD_FreePreparsedData(pp);
                if (caps.UsagePage == 1 && caps.InputReportByteLength >= 8)
                    return new HidHandle { H = h, ReportLength = caps.InputReportByteLength };
            }
            h.Dispose();
        }
        return null;
    }

    // ---------- SendInput ----------
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);

    static readonly HashSet<int> Extended = new() { 0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B, 0x2C };

    /// <summary>Press or release a virtual key. VK_LBUTTON/RBUTTON/MBUTTON/XBUTTON1/XBUTTON2 are sent as mouse button input.</summary>
    public static void SendKey(int vk, bool up)
    {
        if (vk is 0x01 or 0x02 or 0x04 or 0x05 or 0x06) { SendMouseButton(vk, up); return; }
        var i = new INPUT { type = 1 };
        i.u.ki.wVk = (ushort)vk;
        i.u.ki.wScan = (ushort)MapVirtualKeyW((uint)vk, 0);
        i.u.ki.dwFlags = (up ? 2u : 0u) | (Extended.Contains(vk) ? 1u : 0u);
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }

    static void SendMouseButton(int vk, bool up)
    {
        var i = new INPUT { type = 0 };
        switch (vk)
        {
            case 0x01: i.u.mi.dwFlags = up ? 0x0004u : 0x0002u; break;   // MOUSEEVENTF_LEFTUP / LEFTDOWN
            case 0x02: i.u.mi.dwFlags = up ? 0x0010u : 0x0008u; break;   // RIGHTUP / RIGHTDOWN
            case 0x04: i.u.mi.dwFlags = up ? 0x0040u : 0x0020u; break;   // MIDDLEUP / MIDDLEDOWN
            default: i.u.mi.dwFlags = up ? 0x0100u : 0x0080u; i.u.mi.mouseData = vk == 0x05 ? 1u : 2u; break; // XUP / XDOWN, XBUTTON1/2
        }
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }
}
