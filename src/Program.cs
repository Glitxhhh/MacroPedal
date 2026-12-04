namespace MacroPedal;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "MacroPedal-single-instance", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        var cfg = AppCfg.Load();
        var engine = new PedalEngine(cfg);
        engine.Start();
        var shifter = new ShifterEngine(cfg);
        shifter.Start();
        Application.Run(new MainForm(cfg, engine, shifter));
    }
}
