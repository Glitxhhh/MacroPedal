"""MacroPedal: turn PXN V9 Gen 2 pedals (VID 36E6 / PID 4001) into hotkeys. No dependencies, Windows only.

  python macropedal.py            run the mapper (reads config.json next to this file)
  python macropedal.py --monitor  live view of the 3 pedal values (to see which is which)

Report layout (10 bytes): [0]=0x01 id, [1]=?, [2:4]=pedal A, [4:6]=pedal B, [6:8]=pedal C (uint16 LE, 0..65535).
"""
import ctypes, json, os, sys, time
from ctypes import wintypes as w

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import rawhid  # device enumeration/open helpers (same folder)

CONFIG = os.path.join(HERE, "config.json")

DEFAULT_CONFIG = {
    "_help": "keys: 'F13', 'ctrl+shift+m', 'ctrl+alt+b'... mode 'tap' = press+release on pedal down; "
             "'hold' = key held while pedal is down. press_pct/release_pct give hysteresis.",
    "pedals": {
        "A": {"offset": 2, "keys": "F13", "mode": "tap",  "press_pct": 40, "release_pct": 20},
        "B": {"offset": 4, "keys": "F14", "mode": "tap",  "press_pct": 40, "release_pct": 20},
        "C": {"offset": 6, "keys": "F15", "mode": "tap",  "press_pct": 40, "release_pct": 20},
    },
}

# ---------------- SendInput ----------------
user32 = ctypes.WinDLL("user32", use_last_error=True)
INPUT_KEYBOARD, KEYEVENTF_KEYUP, KEYEVENTF_EXTENDEDKEY = 1, 0x2, 0x1
ULONG_PTR = ctypes.c_size_t

class KEYBDINPUT(ctypes.Structure):
    _fields_ = [("wVk", w.WORD), ("wScan", w.WORD), ("dwFlags", w.DWORD), ("time", w.DWORD), ("dwExtraInfo", ULONG_PTR)]
class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", w.LONG), ("dy", w.LONG), ("mouseData", w.DWORD), ("dwFlags", w.DWORD), ("time", w.DWORD), ("dwExtraInfo", ULONG_PTR)]
class _U(ctypes.Union):
    _fields_ = [("ki", KEYBDINPUT), ("mi", MOUSEINPUT)]
class INPUT(ctypes.Structure):
    _anonymous_ = ("u",)
    _fields_ = [("type", w.DWORD), ("u", _U)]

MODS = {"ctrl": 0x11, "control": 0x11, "shift": 0x10, "alt": 0x12, "win": 0x5B}
NAMED = {"space": 0x20, "enter": 0x0D, "tab": 0x09, "esc": 0x1B, "backspace": 0x08, "insert": 0x2D,
         "delete": 0x2E, "home": 0x24, "end": 0x23, "pageup": 0x21, "pagedown": 0x22,
         "left": 0x25, "up": 0x26, "right": 0x27, "down": 0x28, "pause": 0x13, "printscreen": 0x2C,
         "mute": 0xAD, "volumedown": 0xAE, "volumeup": 0xAF, "playpause": 0xB3, "nexttrack": 0xB0, "prevtrack": 0xB1}
EXTENDED = {0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B, 0x2C}

def parse_keys(spec):
    vks = []
    for part in spec.lower().replace(" ", "").split("+"):
        if part in MODS: vks.append(MODS[part])
        elif part in NAMED: vks.append(NAMED[part])
        elif part.startswith("f") and part[1:].isdigit() and 1 <= int(part[1:]) <= 24: vks.append(0x6F + int(part[1:]))
        elif len(part) == 1 and part.isalnum(): vks.append(ord(part.upper()))
        else: raise ValueError(f"unknown key '{part}' in '{spec}'")
    return vks

def _send(vk, up):
    i = INPUT(type=INPUT_KEYBOARD)
    i.ki.wVk = vk
    i.ki.wScan = user32.MapVirtualKeyW(vk, 0)
    i.ki.dwFlags = (KEYEVENTF_KEYUP if up else 0) | (KEYEVENTF_EXTENDEDKEY if vk in EXTENDED else 0)
    user32.SendInput(1, ctypes.byref(i), ctypes.sizeof(INPUT))

def press(vks):   [ _send(v, False) for v in vks ]
def release(vks): [ _send(v, True) for v in reversed(vks) ]

# ---------------- main loop ----------------
def load_config():
    if not os.path.exists(CONFIG):
        with open(CONFIG, "w") as f: json.dump(DEFAULT_CONFIG, f, indent=2)
        print("wrote default", CONFIG)
    with open(CONFIG) as f: return json.load(f)

def read_loop(monitor):
    devs = [d for d in rawhid.open_matching(quiet=True) if d[2].UsagePage == 1 and d[2].InputReportByteLength]
    if not devs: return False
    path, h, caps = devs[0]
    n = caps.InputReportByteLength
    buf = (ctypes.c_ubyte * n)(); got = w.DWORD()
    cfg = load_config()
    pedals = {}
    for name, p in cfg["pedals"].items():
        pedals[name] = dict(p, vks=parse_keys(p["keys"]), down=False)
    print("connected; pedals:", {k: v["keys"] for k, v in pedals.items()}, flush=True)
    while True:
        if not rawhid.k32.ReadFile(h, buf, n, ctypes.byref(got), None):
            print("device lost", flush=True); rawhid.k32.CloseHandle(h); return True
        data = bytes(buf[:got.value])
        if len(data) < 8: continue
        vals = {name: int.from_bytes(data[p["offset"]:p["offset"] + 2], "little") for name, p in pedals.items()}
        if monitor:
            print("\r" + "  ".join(f"{k}:{'#' * (v * 20 // 65535):<20}{v * 100 // 65535:3d}%" for k, v in vals.items()), end="", flush=True)
            continue
        for name, p in pedals.items():
            pct = vals[name] * 100 / 65535
            if not p["down"] and pct >= p["press_pct"]:
                p["down"] = True
                press(p["vks"])
                if p["mode"] == "tap": release(p["vks"])
            elif p["down"] and pct <= p["release_pct"]:
                p["down"] = False
                if p["mode"] == "hold": release(p["vks"])

if __name__ == "__main__":
    monitor = "--monitor" in sys.argv
    while True:
        try:
            if not read_loop(monitor):
                print("pedals not found, retrying...", flush=True)
        except KeyboardInterrupt:
            break
        time.sleep(2)
