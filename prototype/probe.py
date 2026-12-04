"""Probe: print joystick state changes for the pedals via WinMM (no dependencies)."""
import ctypes, time, sys
from ctypes import wintypes

winmm = ctypes.WinDLL("winmm")

class JOYINFOEX(ctypes.Structure):
    _fields_ = [(n, wintypes.DWORD) for n in (
        "dwSize", "dwFlags", "dwXpos", "dwYpos", "dwZpos", "dwRpos", "dwUpos", "dwVpos",
        "dwButtons", "dwButtonNumber", "dwPOV", "dwReserved1", "dwReserved2")]

JOY_RETURNALL = 0xFF
AXES = ("dwXpos", "dwYpos", "dwZpos", "dwRpos", "dwUpos", "dwVpos")

# find which joystick ids are present
found = []
for i in range(16):
    j = JOYINFOEX(); j.dwSize = ctypes.sizeof(j); j.dwFlags = JOY_RETURNALL
    if winmm.joyGetPosEx(i, ctypes.byref(j)) == 0:
        found.append(i)
print("joystick ids present:", found)
if not found:
    sys.exit(1)

secs = float(sys.argv[1]) if len(sys.argv) > 1 else 20
last = {}
end = time.time() + secs
print(f"Press/release each pedal (and shifter) for {secs:.0f}s...")
while time.time() < end:
    for i in found:
        j = JOYINFOEX(); j.dwSize = ctypes.sizeof(j); j.dwFlags = JOY_RETURNALL
        winmm.joyGetPosEx(i, ctypes.byref(j))
        state = tuple(getattr(j, a) for a in AXES) + (j.dwButtons, j.dwPOV)
        if last.get(i) != state:
            last[i] = state
            print(f"id{i}", dict(zip(("X","Y","Z","R","U","V","btn","pov"), state)), f"btn={j.dwButtons:#x}")
    time.sleep(0.01)
