namespace MacroPedal;

/// <summary>Background thread: reads pedal reports, exposes live values, fires hotkeys when Enabled.</summary>
public sealed class PedalEngine
{
    const ushort Vid = 0x36E6, Pid = 0x4001;

    readonly AppCfg cfg;
    readonly bool[] down = new bool[16];
    readonly double[] extreme = new double[16];   // deepest point while down, shallowest point while up (rapid trigger)
    readonly double[] releaseAt = new double[16]; // current release point, for the meter
    const double Hysteresis = 3;                  // below PressPct - this always releases, so noise at the actuation point can't chatter
    public readonly int[] Values = new int[16];   // raw 0..65535 per pedal
    public volatile bool Connected;
    public volatile bool Enabled;
    public volatile bool Capturing;               // set while a hotkey box is focused so pedals don't type into it
    public bool IsDown(int i) => down[i];
    public int ReleasePoint(int i) => (int)releaseAt[i];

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

    /// <summary>
    /// The binding goes down when the pedal is pushed past the actuation point and comes back up when it is lifted,
    /// so a quick press is a tap and a long press is a hold, for keys and mouse buttons alike.
    /// With rapid trigger on, release and re-press follow the pedal's direction of travel instead of fixed points:
    /// lifting RapidPct off the deepest point releases, pushing RapidPct back in from the shallowest point re-presses.
    /// </summary>
    void Evaluate(int i, PedalCfg p, double pct)
    {
        double floor = Math.Max(0, p.PressPct - Hysteresis);
        double rapid = Math.Clamp(p.RapidPct, 0, 50);
        if (!down[i])
        {
            extreme[i] = Math.Min(extreme[i], pct);
            bool press = pct >= p.PressPct && (rapid <= 0 || pct - extreme[i] >= rapid || extreme[i] < floor);
            if (!press) { releaseAt[i] = floor; return; }
            down[i] = true; extreme[i] = pct;
            if (!Enabled || Capturing) return;
            var vks = PedalCfg.ParseKeys(p.Keys);
            lock (held) { foreach (var k in vks) Native.SendKey(k, false); held[i] = vks; }
        }
        else
        {
            extreme[i] = Math.Max(extreme[i], pct);
            releaseAt[i] = rapid > 0 ? Math.Max(floor, extreme[i] - rapid) : floor;
            if (pct > releaseAt[i] && pct >= floor) return;
            down[i] = false; extreme[i] = pct;
            Release(i);
        }
    }

    // What each pedal actually pressed, so a rebind or toggle mid-press still releases the right inputs.
    readonly int[]?[] held = new int[]?[16];

    void Release(int i)
    {
        int[]? vks;
        lock (held) { vks = held[i]; held[i] = null; }
        if (vks != null) foreach (var k in vks.Reverse()) Native.SendKey(k, true);
    }

    /// <summary>Release anything held (device lost or mapping switched off mid-press).</summary>
    public void ReleaseAll()
    {
        for (int i = 0; i < held.Length; i++) Release(i);
    }
}
