import sys, time, threading, ctypes, collections
import rawhid
rawhid.VID, rawhid.PID = 0x11FF, 0xB772
path, h, caps = rawhid.open_matching(quiet=True)[0]
n = caps.InputReportByteLength
buf = (ctypes.c_ubyte * n)(); got = ctypes.c_ulong()
stats = collections.defaultdict(lambda: {"n":0,"X":[255,0],"Y":[255,0],"b3":set(),"b4":set()})
end = time.time() + float(sys.argv[1])
def rd():
    while True:
        rawhid.k32.ReadFile(h, buf, n, ctypes.byref(got), None)
        c = bytes(buf[:got.value]); s = stats[(c[1], c[2], c[7:].hex())]
        s["n"] += 1; s["X"] = [min(s["X"][0],c[5]), max(s["X"][1],c[5])]; s["Y"] = [min(s["Y"][0],c[6]), max(s["Y"][1],c[6])]
        s["b3"].add(c[3]); s["b4"].add(c[4])
threading.Thread(target=rd, daemon=True).start()
while time.time() < end: time.sleep(0.2)
for (b1,b2,rest),s in sorted(stats.items()):
    print(f"byte1={b1:02x} byte2={b2:02x} rest={rest} reports={s['n']} X={s['X']} Y={s['Y']} b3={sorted(s['b3'])} b4={sorted(s['b4'])}")
