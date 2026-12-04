"""Raw HID dumper (ctypes, no deps): prints input reports from every HID interface of VID/PID on change."""
import ctypes, sys, threading, time
from ctypes import wintypes as w

VID, PID = (int(sys.argv[2],16), int(sys.argv[3],16)) if len(sys.argv) > 3 else (0x36E6, 0x4001)
k32 = ctypes.WinDLL("kernel32", use_last_error=True)
setupapi = ctypes.WinDLL("setupapi", use_last_error=True)
hid = ctypes.WinDLL("hid")

class GUID(ctypes.Structure):
    _fields_ = [("a", w.DWORD), ("b", w.WORD), ("c", w.WORD), ("d", ctypes.c_ubyte * 8)]
class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
    _fields_ = [("cbSize", w.DWORD), ("Guid", GUID), ("Flags", w.DWORD), ("Reserved", ctypes.c_void_p)]
class HIDD_ATTRIBUTES(ctypes.Structure):
    _fields_ = [("Size", w.ULONG), ("VendorID", w.USHORT), ("ProductID", w.USHORT), ("Ver", w.USHORT)]
class HIDP_CAPS(ctypes.Structure):
    _fields_ = [("Usage", w.USHORT), ("UsagePage", w.USHORT), ("InputReportByteLength", w.USHORT),
                ("OutputReportByteLength", w.USHORT), ("FeatureReportByteLength", w.USHORT),
                ("Reserved", w.USHORT * 17), ("NumberLinkCollectionNodes", w.USHORT),
                ("NumberInputButtonCaps", w.USHORT), ("NumberInputValueCaps", w.USHORT),
                ("NumberInputDataIndices", w.USHORT), ("NumberOutputButtonCaps", w.USHORT),
                ("NumberOutputValueCaps", w.USHORT), ("NumberOutputDataIndices", w.USHORT),
                ("NumberFeatureButtonCaps", w.USHORT), ("NumberFeatureValueCaps", w.USHORT),
                ("NumberFeatureDataIndices", w.USHORT)]

k32.CreateFileW.restype = w.HANDLE
k32.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, ctypes.c_void_p, w.DWORD, w.DWORD, w.HANDLE]
setupapi.SetupDiGetClassDevsW.restype = w.HANDLE
setupapi.SetupDiGetClassDevsW.argtypes = [ctypes.POINTER(GUID), w.LPCWSTR, w.HWND, w.DWORD]
setupapi.SetupDiEnumDeviceInterfaces.argtypes = [w.HANDLE, ctypes.c_void_p, ctypes.POINTER(GUID), w.DWORD, ctypes.POINTER(SP_DEVICE_INTERFACE_DATA)]
setupapi.SetupDiGetDeviceInterfaceDetailW.argtypes = [w.HANDLE, ctypes.POINTER(SP_DEVICE_INTERFACE_DATA), ctypes.c_void_p, w.DWORD, ctypes.POINTER(w.DWORD), ctypes.c_void_p]
hid.HidD_GetPreparsedData.argtypes = [w.HANDLE, ctypes.POINTER(ctypes.c_void_p)]
hid.HidP_GetCaps.argtypes = [ctypes.c_void_p, ctypes.POINTER(HIDP_CAPS)]
hid.HidD_GetAttributes.argtypes = [w.HANDLE, ctypes.POINTER(HIDD_ATTRIBUTES)]
k32.ReadFile.argtypes = [w.HANDLE, ctypes.c_void_p, w.DWORD, ctypes.POINTER(w.DWORD), ctypes.c_void_p]


def enumerate_paths():
    g = GUID(); hid.HidD_GetHidGuid(ctypes.byref(g))
    hdev = setupapi.SetupDiGetClassDevsW(ctypes.byref(g), None, None, 0x12)  # PRESENT|DEVICEINTERFACE
    out, i = [], 0
    while True:
        d = SP_DEVICE_INTERFACE_DATA(); d.cbSize = ctypes.sizeof(d)
        if not setupapi.SetupDiEnumDeviceInterfaces(hdev, None, ctypes.byref(g), i, ctypes.byref(d)):
            break
        i += 1
        need = w.DWORD()
        setupapi.SetupDiGetDeviceInterfaceDetailW(hdev, ctypes.byref(d), None, 0, ctypes.byref(need), None)
        buf = ctypes.create_string_buffer(need.value)
        ctypes.c_uint32.from_buffer(buf).value = 8 if ctypes.sizeof(ctypes.c_void_p) == 8 else 6
        if setupapi.SetupDiGetDeviceInterfaceDetailW(hdev, ctypes.byref(d), buf, need, None, None):
            out.append(ctypes.wstring_at(ctypes.addressof(buf) + 4))
    return out


def open_matching(quiet=False):
    devs = []
    for p in enumerate_paths():
        if f"vid_{VID:04x}&pid_{PID:04x}" not in p.lower():
            continue
        h = k32.CreateFileW(p, 0xC0000000, 3, None, 3, 0, None)  # R/W, shared
        if h in (None, w.HANDLE(-1).value):
            h = k32.CreateFileW(p, 0x80000000, 3, None, 3, 0, None)  # read-only fallback
        if h in (None, w.HANDLE(-1).value):
            print("cannot open", p, ctypes.get_last_error()); continue
        pp = ctypes.c_void_p(); hid.HidD_GetPreparsedData(h, ctypes.byref(pp))
        caps = HIDP_CAPS(); hid.HidP_GetCaps(pp, ctypes.byref(caps))
        devs.append((p, h, caps))
        if not quiet:
            print(f"opened {p}\n   usagePage={caps.UsagePage:#x} usage={caps.Usage:#x} inLen={caps.InputReportByteLength}")
    return devs


def reader(path, h, caps):
    n = caps.InputReportByteLength
    if n == 0:
        return
    buf = (ctypes.c_ubyte * n)(); got = w.DWORD(); last = None
    while True:
        if not k32.ReadFile(h, buf, n, ctypes.byref(got), None):
            print("read error", path[-30:], ctypes.get_last_error()); return
        cur = bytes(buf[:got.value])
        if cur != last:
            last = cur
            print(f"[{path.split('#')[-2][-8:] if '#' in path else path[-8:]} up={caps.UsagePage:#x}] {cur.hex(' ')}", flush=True)


if __name__ == "__main__":
    secs = float(sys.argv[1]) if len(sys.argv) > 1 else 30
    devs = open_matching()
    for p, h, c in devs:
        threading.Thread(target=reader, args=(p, h, c), daemon=True).start()
    print(f"-- press pedals now ({secs:.0f}s) --", flush=True)
    time.sleep(secs)
