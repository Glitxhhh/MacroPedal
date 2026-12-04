using System.Drawing.Drawing2D;

namespace MacroPedal;

/// <summary>Textbox that records the next key combo or mouse button pressed while focused.</summary>
sealed class HotkeyBox : TextBox
{
    public event Action<string>? HotkeyChanged;
    public Action<bool>? CaptureStateChanged;

    public HotkeyBox() { ReadOnly = true; BackColor = SystemColors.Window; Cursor = Cursors.Hand; TextAlign = HorizontalAlignment.Center; }

    public void SetKeys(string keys) => Text = string.IsNullOrEmpty(keys) ? "(unbound)" : keys;

    protected override void OnEnter(EventArgs e) { base.OnEnter(e); CaptureStateChanged?.Invoke(true); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); CaptureStateChanged?.Invoke(false); }

    protected override void WndProc(ref Message m)
    {
        const int WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207, WM_XBUTTONDOWN = 0x20B, WM_CONTEXTMENU = 0x7B;
        if (m.Msg == WM_CONTEXTMENU) return;
        // The click that focuses the box only arms it; a click while it is already focused is recorded.
        if (Focused && m.Msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN)
        {
            string btn = m.Msg switch
            {
                WM_LBUTTONDOWN => "MouseLeft",
                WM_RBUTTONDOWN => "MouseRight",
                WM_MBUTTONDOWN => "MouseMiddle",
                _ => ((m.WParam.ToInt64() >> 16) & 0xFFFF) == 1 ? "Mouse4" : "Mouse5",
            };
            Record(Control.ModifierKeys, btn);
            if (m.Msg == WM_XBUTTONDOWN) m.Result = (IntPtr)1;
            return;
        }
        base.WndProc(ref m);
    }

    void Record(Keys mods, string main)
    {
        var parts = new List<string>();
        if ((mods & Keys.Control) != 0) parts.Add("Ctrl");
        if ((mods & Keys.Shift) != 0) parts.Add("Shift");
        if ((mods & Keys.Alt) != 0) parts.Add("Alt");
        parts.Add(main);
        var spec = string.Join("+", parts);
        Text = spec;
        HotkeyChanged?.Invoke(spec);
        Parent?.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!Focused) return base.ProcessCmdKey(ref msg, keyData);
        var main = keyData & Keys.KeyCode;
        if (main is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        if (main == Keys.Escape && (keyData & Keys.Modifiers) == 0) { Parent?.Focus(); return true; } // Esc = cancel
        Record(keyData, main.ToString());
        return true;
    }
}

sealed class Meter : Control
{
    public int Value, Press, Release; public bool Down;
    public Meter() { DoubleBuffered = true; Height = 22; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var r = ClientRectangle; r.Width -= 1; r.Height -= 1;
        g.FillRectangle(Brushes.WhiteSmoke, r);
        int w = (int)(r.Width * Value / 65535.0);
        using (var b = new SolidBrush(Down ? Color.FromArgb(46, 160, 67) : Color.SteelBlue)) g.FillRectangle(b, 0, 0, w, r.Height);
        using (var p = new Pen(Color.FromArgb(46, 160, 67), 2)) g.DrawLine(p, r.Width * Press / 100, 0, r.Width * Press / 100, r.Height);
        using (var p = new Pen(Color.Gray, 1) { DashStyle = DashStyle.Dash }) g.DrawLine(p, r.Width * Release / 100, 0, r.Width * Release / 100, r.Height);
        g.DrawRectangle(Pens.Gray, r);
    }
}

/// <summary>Live view of the shifter stick position and the recorded gear zones.</summary>
sealed class ShifterPad : Control
{
    readonly ShifterEngine eng; readonly ShifterCfg cfg;
    public ShifterPad(ShifterEngine eng, ShifterCfg cfg) { this.eng = eng; this.cfg = cfg; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Math.Min(Width, Height) - 1; float k = s / 256f;
        g.FillRectangle(Brushes.WhiteSmoke, 0, 0, s, s); g.DrawRectangle(Pens.Gray, 0, 0, s, s);
        for (int i = 0; i < cfg.Gears.Count; i++)
        {
            var gr = cfg.Gears[i]; if (gr.X < 0) continue;
            float rr = cfg.Radius * k, cx = gr.X * k, cy = gr.Y * k;
            bool cur = eng.CurrentGear == i;
            using (var b = new SolidBrush(cur ? Color.FromArgb(120, 46, 160, 67) : Color.FromArgb(60, 70, 130, 180))) g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
            g.DrawEllipse(Pens.SteelBlue, cx - rr, cy - rr, rr * 2, rr * 2);
            var t = gr.Name == "Neutral" ? "N" : gr.Name;
            var sz = g.MeasureString(t, Font);
            g.DrawString(t, Font, Brushes.Black, cx - sz.Width / 2, cy - sz.Height / 2);
        }
        g.FillEllipse(Brushes.OrangeRed, eng.X * k - 4, eng.Y * k - 4, 8, 8);
        if (eng.Pushed) g.DrawString("PUSHED", Font, Brushes.OrangeRed, 4, 4);
    }
}

sealed class MainForm : Form
{
    readonly AppCfg cfg; readonly PedalEngine pedals; readonly ShifterEngine shifter;
    readonly Label lblStatus = new();
    readonly CheckBox btnToggle = new();
    readonly List<Meter> meters = new();
    readonly List<(Button btn, ShifterBtnCfg cfg)> learnBtns = new();
    readonly List<(Button btn, GearCfg cfg)> recBtns = new();
    readonly ShifterPad pad;
    readonly NotifyIcon tray = new();
    readonly ToolStripMenuItem trayToggle = new("Mapping enabled") { CheckOnClick = true };
    readonly Icon iconOn, iconOff;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 30 };
    readonly TabPage pedalsTab = new("Pedals"), shifterTab = new("Shifter");
    readonly TabControl tabs = new();
    bool exiting, startHidden;
    readonly Button btnUpdate = new();
    UpdateInfo? update; bool updating, updateNotified;
    readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };

    void SetCapturing(bool on) { pedals.Capturing = on; shifter.Capturing = on; }

    public MainForm(AppCfg cfg, PedalEngine pedals, ShifterEngine shifter)
    {
        this.cfg = cfg; this.pedals = pedals; this.shifter = shifter; startHidden = cfg.StartInTray;
        Text = "MacroPedal — PXN V9"; ClientSize = new Size(560, 590);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; Font = new Font("Segoe UI", 9f);
        iconOn = MakeIcon(Color.FromArgb(46, 160, 67)); iconOff = MakeIcon(Color.Gray);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? iconOn;   // the icon embedded in the exe (app.ico)

        lblStatus.SetBounds(16, 8, 340, 40); lblStatus.Font = new Font(Font, FontStyle.Bold);
        btnToggle.Appearance = Appearance.Button; btnToggle.TextAlign = ContentAlignment.MiddleCenter;
        btnToggle.SetBounds(360, 10, 184, 34); btnToggle.FlatStyle = FlatStyle.Flat; btnToggle.Font = new Font(Font.FontFamily, 10f, FontStyle.Bold);
        btnToggle.CheckedChanged += (_, _) => SetEnabled(btnToggle.Checked);
        var hint = new Label { Text = "Click a binding box, then press a key combo or click a mouse button in it (Esc cancels).", AutoSize = false, ForeColor = Color.DimGray };
        hint.SetBounds(16, 52, 528, 20);
        Controls.AddRange(new Control[] { lblStatus, btnToggle, hint });

        tabs.Bounds = new Rectangle(8, 76, 544, 440);
        tabs.TabPages.Add(pedalsTab);          // the Shifter tab is added only while a shifter is detected (see Tick)
        Controls.Add(tabs);

        for (int i = 0; i < cfg.Pedals.Count; i++) AddPedalRow(i, 6 + i * 110);

        // ---- shifter tab ----
        pad = new ShifterPad(shifter, cfg.Shifter) { Bounds = new Rectangle(388, 28, 140, 140) };
        shifterTab.Controls.Add(pad);
        int y = 6;
        shifterTab.Controls.Add(new Label { Text = "Buttons", AutoSize = true, Location = new Point(6, y), Font = new Font(Font, FontStyle.Bold) });
        y += 22;
        foreach (var b in cfg.Shifter.Buttons.Where(x => !x.Name.StartsWith("Push")))   // push-down is internal (selects R), not a user button
        {
            AddShifterRow(b.Name, b.Keys, y, s => { b.Keys = s; cfg.Save(); }, "Learn", () => StartLearn(b), () => { b.Keys = ""; cfg.Save(); }, learn: b);
            y += 30;
        }
        y += 8;
        shifterTab.Controls.Add(new Label { Text = "Gears  (hold it in the gear, click Record; for R keep it pushed down)", AutoSize = true, Location = new Point(6, y), Font = new Font(Font, FontStyle.Bold) });
        y += 22;
        foreach (var g in cfg.Shifter.Gears)
        {
            AddShifterRow(g.Name, g.Keys, y, s => { g.Keys = s; cfg.Save(); }, "Record", () => RecordGear(g), () => { g.Keys = ""; cfg.Save(); }, gear: g);
            y += 30;
        }

        var lm = new Label { Text = "Gear action", AutoSize = true, Location = new Point(388, 184) };
        var mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(388, 204, 140, 24) };
        mode.Items.AddRange(new object[] { "Tap", "Hold" }); mode.SelectedItem = cfg.Shifter.Mode;
        mode.SelectedIndexChanged += (_, _) => { shifter.ReleaseAll(); cfg.Shifter.Mode = (string)mode.SelectedItem!; cfg.Save(); };
        var lr = new Label { Text = "Gear zone size", AutoSize = true, Location = new Point(388, 240) };
        var rad = new NumericUpDown { Minimum = 4, Maximum = 80, Value = Math.Clamp(cfg.Shifter.Radius, 4, 80), Bounds = new Rectangle(388, 260, 70, 24) };
        rad.ValueChanged += (_, _) => { cfg.Shifter.Radius = (int)rad.Value; cfg.Save(); };
        var note = new Label { Text = "Tap = press once when you enter a gear.\nHold = held while in the gear.\nThe dot is the stick; circles are recorded gears.", AutoSize = false, ForeColor = Color.DimGray, Bounds = new Rectangle(388, 296, 140, 90) };
        shifterTab.Controls.AddRange(new Control[] { lm, mode, lr, rad, note });

        int by = 524;
        var chkTray = new CheckBox { Text = "Closing the window keeps running in the tray", Checked = cfg.CloseToTray, AutoSize = true, Location = new Point(16, by) };
        chkTray.CheckedChanged += (_, _) => { cfg.CloseToTray = chkTray.Checked; cfg.Save(); };
        var chkHidden = new CheckBox { Text = "Start hidden in tray", Checked = cfg.StartInTray, AutoSize = true, Location = new Point(16, by + 24) };
        chkHidden.CheckedChanged += (_, _) => { cfg.StartInTray = chkHidden.Checked; cfg.Save(); };
        Controls.AddRange(new Control[] { chkTray, chkHidden });

        btnUpdate.SetBounds(344, 528, 208, 38); btnUpdate.Visible = false; btnUpdate.FlatStyle = FlatStyle.Flat;
        btnUpdate.BackColor = Color.FromArgb(0, 120, 212); btnUpdate.ForeColor = Color.White; btnUpdate.Font = new Font(Font, FontStyle.Bold);
        btnUpdate.Click += async (_, _) => await InstallUpdate();
        Controls.Add(btnUpdate);
        updateTimer.Tick += async (_, _) => await CheckForUpdate();
        updateTimer.Start();
        _ = CheckForUpdate();

        // tray
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowWindow());
        menu.Items.Add(trayToggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; Close(); });
        trayToggle.Click += (_, _) => SetEnabled(trayToggle.Checked);
        tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.DoubleClick += (_, _) => ShowWindow();
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        SetEnabled(cfg.Enabled, save: false);
        RefreshShifterButtons();
        timer.Tick += (_, _) => Tick(); timer.Start();
    }

    void AddShifterRow(string name, string keys, int y, Action<string> onKeys, string actionText, Action onAction, Action onClear,
        ShifterBtnCfg? learn = null, GearCfg? gear = null)
    {
        var lbl = new Label { Text = name, Bounds = new Rectangle(6, y + 3, 66, 20) };
        var hk = new HotkeyBox { Bounds = new Rectangle(74, y, 150, 24) };
        hk.SetKeys(keys);
        hk.HotkeyChanged += onKeys; hk.CaptureStateChanged = SetCapturing;
        var act = new Button { Text = actionText, Bounds = new Rectangle(232, y - 1, 90, 26) };
        act.Click += (_, _) => { onAction(); RefreshShifterButtons(); };
        var clr = new Button { Text = "Clear", Bounds = new Rectangle(326, y - 1, 48, 26) };
        clr.Click += (_, _) => { onClear(); hk.SetKeys(""); };
        shifterTab.Controls.AddRange(new Control[] { lbl, hk, act, clr });
        if (learn != null) learnBtns.Add((act, learn));
        if (gear != null) recBtns.Add((act, gear));
    }

    void StartLearn(ShifterBtnCfg b) { shifter.LearnIndex = cfg.Shifter.Buttons.IndexOf(b); }
    void RecordGear(GearCfg g) { g.X = shifter.X; g.Y = shifter.Y; cfg.Save(); }

    void RefreshShifterButtons()
    {
        foreach (var (btn, c) in learnBtns)
            btn.Text = shifter.LearnIndex >= 0 && cfg.Shifter.Buttons[shifter.LearnIndex] == c ? "Press it…" : c.Byte >= 0 ? "✓ Re-learn" : "Learn";
        foreach (var (btn, g) in recBtns) btn.Text = g.X >= 0 ? "✓ Re-record" : "Record";
    }

    void AddPedalRow(int i, int y)
    {
        var p = cfg.Pedals[i];
        var gb = new GroupBox { Text = $"Pedal {i + 1}", Bounds = new Rectangle(4, y, 528, 104) };
        var name = new TextBox { Text = p.Name, Bounds = new Rectangle(12, 22, 130, 24) };
        name.TextChanged += (_, _) => { p.Name = name.Text; cfg.Save(); };
        var hk = new HotkeyBox { Bounds = new Rectangle(150, 22, 306, 24) };
        hk.SetKeys(p.Keys);
        hk.HotkeyChanged += s => { p.Keys = s; cfg.Save(); };
        hk.CaptureStateChanged = SetCapturing;
        var clear = new Button { Text = "Clear", Bounds = new Rectangle(464, 21, 52, 26) };
        clear.Click += (_, _) => { p.Keys = ""; hk.SetKeys(""); cfg.Save(); };

        var meter = new Meter { Bounds = new Rectangle(12, 54, 504, 22), Press = p.PressPct, Release = p.PressPct };
        meters.Add(meter);

        var l1 = new Label { Text = "Actuation %", AutoSize = true, Location = new Point(12, 82) };
        var press = new NumericUpDown { Minimum = 5, Maximum = 95, Value = Math.Clamp(p.PressPct, 5, 95), Bounds = new Rectangle(90, 78, 56, 22) };
        var l2 = new Label { Text = "Rapid trigger %", AutoSize = true, Location = new Point(170, 82) };
        var rapid = new NumericUpDown { Minimum = 0, Maximum = 50, Value = Math.Clamp(p.RapidPct, 0, 50), Bounds = new Rectangle(266, 78, 56, 22) };
        var l3 = new Label { Text = "(0 = off)", AutoSize = true, ForeColor = Color.DimGray, Location = new Point(326, 82) };
        press.ValueChanged += (_, _) => { p.PressPct = (int)press.Value; meter.Press = p.PressPct; cfg.Save(); };
        rapid.ValueChanged += (_, _) => { p.RapidPct = (int)rapid.Value; cfg.Save(); };
        var tips = new ToolTip();
        tips.SetToolTip(press, "How far the pedal must be pushed before the binding goes down.");
        tips.SetToolTip(rapid, "Lifting this far off the deepest point releases; pushing this far back in presses again,\nwithout returning to the actuation point. 0 = release only below the actuation point.");
        gb.Controls.AddRange(new Control[] { name, hk, clear, meter, l1, press, l2, rapid, l3 });
        pedalsTab.Controls.Add(gb);
    }

    void SetEnabled(bool on, bool save = true)
    {
        pedals.Enabled = on; shifter.Enabled = on; cfg.Enabled = on;
        if (!on) { pedals.ReleaseAll(); shifter.ReleaseAll(); }
        btnToggle.Checked = on; trayToggle.Checked = on;
        btnToggle.Text = on ? "Mapping: ON" : "Mapping: OFF (paused)";
        btnToggle.BackColor = on ? Color.FromArgb(46, 160, 67) : Color.Gainsboro;
        btnToggle.ForeColor = on ? Color.White : Color.Black;
        tray.Icon = on ? iconOn : iconOff;
        tray.Text = on ? "MacroPedal — active" : "MacroPedal — paused";
        if (save) cfg.Save();
    }

    void Tick()
    {
        bool hasShifter = shifter.Connected;
        if (hasShifter && !tabs.TabPages.Contains(shifterTab)) tabs.TabPages.Add(shifterTab);
        else if (!hasShifter && tabs.TabPages.Contains(shifterTab)) tabs.TabPages.Remove(shifterTab);

        string P = pedals.Connected ? "Pedals connected" : "Pedals not connected";
        lblStatus.Text = $"{(pedals.Connected ? "●" : "○")} {P}" + (hasShifter ? "\n● Shifter connected" : "");
        lblStatus.ForeColor = pedals.Connected || shifter.Connected ? Color.FromArgb(46, 160, 67) : Color.DimGray;
        if (!Visible) return;
        if (pedalsTab.Visible)
            for (int i = 0; i < meters.Count; i++) { meters[i].Value = pedals.Values[i]; meters[i].Down = pedals.IsDown(i); meters[i].Release = pedals.ReleasePoint(i); meters[i].Invalidate(); }
        if (shifterTab.Visible) { pad.Invalidate(); RefreshShifterButtons(); }
    }

    async Task CheckForUpdate()
    {
        if (updating) return;
        var u = await Updater.CheckAsync();
        if (u == null || IsDisposed) return;
        update = u;
        btnUpdate.Text = $"Update to v{u.Version}"; btnUpdate.Visible = true;
        if (!updateNotified)
        {
            updateNotified = true;
            tray.BalloonTipTitle = "MacroPedal update available"; tray.BalloonTipText = $"Version {u.Version} is ready to install.";
            tray.ShowBalloonTip(5000);
        }
    }

    async Task InstallUpdate()
    {
        if (update == null || updating) return;
        updating = true; btnUpdate.Enabled = false; btnUpdate.Text = "Downloading…";
        var err = await Updater.DownloadAndRunAsync(update);
        if (err == null) { SetEnabled(cfg.Enabled, save: false); exiting = true; Close(); return; }   // installer relaunches us
        updating = false; btnUpdate.Enabled = true; btnUpdate.Text = $"Update to v{update.Version}";
        if (err != "Update cancelled.") MessageBox.Show(this, err, "MacroPedal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(startHidden ? false : value); startHidden = false; }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && cfg.CloseToTray && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        tray.Visible = false; tray.Dispose(); base.OnFormClosing(e);
    }

    static Icon MakeIcon(Color c)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(c);
            g.FillEllipse(b, 1, 1, 30, 30);
            g.FillRectangle(Brushes.White, 11, 7, 10, 18);      // pedal
            using var dark = new SolidBrush(Color.FromArgb(60, 60, 60));
            for (int y = 10; y < 24; y += 4) g.FillRectangle(dark, 13, y, 6, 2);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
