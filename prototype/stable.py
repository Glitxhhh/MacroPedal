import sys, time, threading, ctypes
import rawhid
rawhid.VID, rawhid.PID = 0x11FF, 0xB772
devs = rawhid.open_matching(quiet=True)
path, h, caps = devs[0]
n = caps.InputReportByteLength
buf = (ctypes.c_ubyte * n)(); got = ctypes.c_ulong()
state = {"cur": None, "t": time.time(), "printed": None}
def rd():
    while True:
        rawhid.k32.ReadFile(h, buf, n, ctypes.byref(got), None)
        c = bytes(buf[:got.value])
        if state["cur"] is None or max(abs(a-b) for a,b in zip(c[1:8], state["cur"][1:8])) > 3 or c[1]!=state["cur"][1]:
            state["cur"], state["t"] = c, time.time()
threading.Thread(target=rd, daemon=True).start()
end = time.time() + float(sys.argv[1]); idx = 0
print("-- go: neutral,1,2,3,4,5,6,7,R,neutral, ~2s each --", flush=True)
while time.time() < end:
    time.sleep(0.1)
    c = state["cur"]
    if c and time.time() - state["t"] > 0.8 and c != state["printed"]:
        state["printed"] = c; idx += 1
        print(f"#{idx}: btn1={c[1]:02x} btn2={c[2]:02x} ax3={c[3]:3d} ax4={c[4]:3d} X={c[5]:3d} Y={c[6]:3d} rest={c[7:].hex()}", flush=True)
