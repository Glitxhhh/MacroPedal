namespace MacroPedal;

/// <summary>PXN shifter (VID 11FF / PID B772): stick X/Y = report bytes 5/6 (0..255); buttons are learned bits.</summary>
public sealed class ShifterEngine
{
    const ushort Vid = 0x11FF, Pid = 0xB772;
    readonly AppCfg cfg;
    ShifterCfg S => cfg.Shifter;

    public volatile bool Connected, Enabled, Capturing;
    public volatile int X = 128, Y = 128;
    public volatile int CurrentGear = -1;     // index into S.Gears, -1 = between gears
    public volatile int LearnIndex = -1;      // button currently being learned, -1 = none
    volatile byte[] raw = new byte[12];
    byte[]? learnBase;
    readonly bool[] btnDown = new bool[8];
    bool initButtons;
    int candidate = -1; long candSince;

    public ShifterEngine(AppCfg cfg) { this.cfg = cfg; Enabled = cfg.Enabled; }

    public void Start()
    {
        new Thread(ReadLoop) { IsBackground = true, Name = "ShifterRead" }.Start();
        new Thread(TickLoop) { IsBackground = true, Name = "ShifterTick" }.Start();
    }

    void ReadLoop()
    {
        while (true)
        {
            using var dev = Native.OpenPedals(Vid, Pid);
            if (dev == null) { Connected = false; Thread.Sleep(1500); continue; }
            var buf = new byte[dev.ReportLength];
            initButtons = false; Connected = true;
            while (dev.Read(buf) >= 8)
            {
                raw = (byte[])buf.Clone();
                X = buf[5]; Y = buf[6];
            }
            Connected = false;
            Thread.Sleep(500);
        }
    }

    public volatile bool Pushed;              // stick pushed down (reverse lock) — only meaningful once "Push (R)" is learned
    public bool PushLearned => S.Buttons.Any(b => b.Name.StartsWith("Push") && b.Byte >= 0);

    bool ReadPush(byte[] r)
    {
        var b = S.Buttons.FirstOrDefault(x => x.Name.StartsWith("Push"));
        return b != null && b.Byte >= 0 && b.Byte < r.Length && (r[b.Byte] & b.Mask) == b.Active;
    }

    int Nearest()
    {
        int best = -1; double bd = double.MaxValue;
        bool pushLearned = PushLearned, pushed = Pushed;
        for (int i = 0; i < S.Gears.Count; i++)
        {
            var g = S.Gears[i];
            if (g.X < 0) continue;
            if (pushLearned && (g.Name == "R") != pushed) continue;   // R only while pushed down; every other gear only while not
            double d = Math.Sqrt(Math.Pow(X - g.X, 2) + Math.Pow(Y - g.Y, 2));
            if (d <= S.Radius && d < bd) { bd = d; best = i; }
        }
        return best;
    }

    static void Tap(string keys)
    {
        var v = PedalCfg.ParseKeys(keys);
        foreach (var k in v) Native.SendKey(k, false);
        foreach (var k in v.Reverse()) Native.SendKey(k, true);
    }

    void TickLoop()
    {
        while (true)
        {
            Thread.Sleep(10);
            if (!Connected) { initButtons = false; continue; }
            var r = raw;
            bool active = Enabled && !Capturing;
            Pushed = ReadPush(r);

            // --- learn a button: first bit (outside stick axes) that differs from the baseline ---
            if (LearnIndex >= 0)
            {
                if (learnBase == null) learnBase = (byte[])r.Clone();
                else
                {
                    for (int b = 1; b < r.Length; b++)
                    {
                        if (b >= 3 && b <= 6) continue;
                        int diff = r[b] ^ learnBase[b];
                        if (diff == 0) continue;
                        int mask = diff & -diff;
                        var btn = S.Buttons[LearnIndex];
                        btn.Byte = b; btn.Mask = mask; btn.Active = r[b] & mask;
                        LearnIndex = -1; learnBase = null; cfg.Save();
                        break;
                    }
                }
                continue;
            }

            // --- buttons ---
            for (int i = 0; i < S.Buttons.Count && i < btnDown.Length; i++)
            {
                var b = S.Buttons[i];
                if (b.Byte < 0 || b.Byte >= r.Length) continue;
                bool act = (r[b.Byte] & b.Mask) == b.Active;
                if (!initButtons) { btnDown[i] = act; continue; }          // don't fire for a latched state at connect
                if (act && !btnDown[i]) { btnDown[i] = true; if (active) Tap(b.Keys); }
                else if (!act && btnDown[i]) btnDown[i] = false;
            }
            initButtons = true;

            // --- gears (must sit in a gear for 100 ms, so sweeping across the gate doesn't fire) ---
            int n = Nearest();
            if (n != candidate) { candidate = n; candSince = Environment.TickCount64; }
            else if (n != CurrentGear && Environment.TickCount64 - candSince >= 100)
            {
                if (S.Mode == "Hold") ReleaseGear();
                CurrentGear = n;
                if (n >= 0 && active)
                {
                    var keys = PedalCfg.ParseKeys(S.Gears[n].Keys);
                    if (S.Mode == "Hold") foreach (var k in keys) Native.SendKey(k, false);
                    else Tap(S.Gears[n].Keys);
                }
            }
        }
    }

    void ReleaseGear()
    {
        int g = CurrentGear;
        if (g >= 0 && g < S.Gears.Count)
            foreach (var k in PedalCfg.ParseKeys(S.Gears[g].Keys).Reverse()) Native.SendKey(k, true);
    }

    /// <summary>Let go of anything held (mapping switched off while in a Hold-mode gear).</summary>
    public void ReleaseAll() { if (S.Mode == "Hold") ReleaseGear(); }
}
