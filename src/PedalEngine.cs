namespace MacroPedal;

/// <summary>Background thread: reads pedal reports, exposes live values, fires hotkeys when Enabled.</summary>
public sealed class PedalEngine
{
    const ushort Vid = 0x36E6, Pid = 0x4001;

    readonly AppCfg cfg;
    readonly bool[] down = new bool[16];
    public readonly int[] Values = new int[16];   // raw 0..65535 per pedal
    public volatile bool Connected;
    public volatile bool Enabled;
    public volatile bool Capturing;               // set while a hotkey box is focused so pedals don't type into it
    public bool IsDown(int i) => down[i];

    public PedalEngine(AppCfg cfg) { this.cfg = cfg; Enabled = cfg.Enabled; }

    public void Start() => new Thread(Run) { IsBackground = true, Name = "PedalEngine" }.Start();

    void Run()
    {
        while (true)
        {
            using var dev = Native.OpenPedals(Vid, Pid);
            if (dev == null) { Connected = false; Thread.Sleep(1500); continue; }
            Connected = true;
            var buf = new byte[dev.ReportLength];
            while (dev.Read(buf) >= 8)
            {
                for (int i = 0; i < cfg.Pedals.Count && i < Values.Length; i++)
                {
                    var p = cfg.Pedals[i];
                    int v = buf[p.Offset] | (buf[p.Offset + 1] << 8);
                    Values[i] = v;
                    Evaluate(i, p, v * 100.0 / 65535);
                }
            }
            Connected = false;
            ReleaseAll();
            Thread.Sleep(500);
        }
    }

    void Evaluate(int i, PedalCfg p, double pct)
    {
        bool active = Enabled && !Capturing;
        if (!down[i] && pct >= p.PressPct)
        {
            down[i] = true;
            if (!active) return;
            var vks = PedalCfg.ParseKeys(p.Keys);
            foreach (var k in vks) Native.SendKey(k, false);
            if (p.Mode == "Tap") foreach (var k in vks.Reverse()) Native.SendKey(k, true);
        }
        else if (down[i] && pct <= p.ReleasePct)
        {
            down[i] = false;
            if (p.Mode == "Hold") foreach (var k in PedalCfg.ParseKeys(p.Keys).Reverse()) Native.SendKey(k, true);
        }
    }

    /// <summary>Release anything held (device lost or mapping switched off mid-press).</summary>
    public void ReleaseAll()
    {
        for (int i = 0; i < cfg.Pedals.Count; i++)
        {
            if (down[i] && cfg.Pedals[i].Mode == "Hold")
                foreach (var k in PedalCfg.ParseKeys(cfg.Pedals[i].Keys).Reverse()) Native.SendKey(k, true);
            down[i] = false;
        }
    }
}
