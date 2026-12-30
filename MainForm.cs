// Z32 KVM by soybean_alien
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Z32KVM;

sealed class MainForm : Form
{
    readonly AppSettings _settings = AppSettings.Load();
    readonly LayoutView _layout = new() { Dock = DockStyle.Top };
    readonly FlowLayoutPanel _cards = new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), BackColor = Theme.Back,
    };
    readonly Label _status = new()
    {
        Dock = DockStyle.Bottom, ForeColor = Theme.Muted, BackColor = Theme.Panel,
        TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
    };
    readonly NotifyIcon _tray = new() { Text = "Z32 KVM", Visible = true };
    readonly Icon _appIcon, _appTrayIcon;
    Icon? _inputsIcon;
    readonly Dictionary<Monitor, Panel> _cardFor = new();
    readonly Dictionary<Monitor, Action> _refreshCard = new();
    List<Monitor> _monitors = new();
    Monitor? _selected;
    FlowLayoutPanel _toolbar = null!, _scenesBar = null!;
    Button _nightButton = null!;
    TrackBar _allBrightness = null!;
    readonly System.Windows.Forms.Timer _poll = new() { Interval = 30_000 };
    readonly System.Windows.Forms.Timer _displayChanged = new() { Interval = 1500 };

    int D(int px) => (int)Math.Round(px * DeviceDpi / 96.0);
    IReadOnlyList<Monitor> Ddc => _monitors.Where(m => m.HasDdc).ToList();

    public MainForm()
    {
        Text = "Z32 KVM";
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(D(980), D(700));
        StartPosition = FormStartPosition.CenterScreen;
        _appIcon = LoadIcon(new Size(32, 32));
        _appTrayIcon = LoadIcon(SystemInformation.SmallIconSize);
        Icon = _appIcon;
        _tray.Icon = _appTrayIcon;

        _toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, BackColor = Theme.Panel, Padding = new Padding(8, 6, 8, 0), WrapContents = false };
        _toolbar.Controls.Add(MakeButton("Refresh", (_, _) => Rescan()));
        _toolbar.Controls.Add(MakeButton("Identify all", (_, _) => _monitors.ForEach(Identify)));
        _toolbar.Controls.Add(MakeButton("Align screens", (_, _) => AlignScreens()));
        _toolbar.Controls.Add(MakeButton("Save scene…", (_, _) => SaveScene()));
        _nightButton = MakeButton("Night mode", (_, _) => ToggleNight());
        _toolbar.Controls.Add(_nightButton);
        _toolbar.Controls.Add(MakeButton("Evening dim…", (_, _) => EditDim()));
        _toolbar.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(D(14), D(9), 0, 0), Text = "All brightness" });
        _allBrightness = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Width = D(160), BackColor = Theme.Panel, Margin = new Padding(0, D(4), 0, 0) };
        Debounce(_allBrightness, v => { foreach (var m in Ddc.Where(x => x.Supports(Monitor.Brightness) && !x.PoweredOff)) SetPercent(m, Monitor.Brightness, v); });
        _toolbar.Controls.Add(_allBrightness);

        _scenesBar = new FlowLayoutPanel { Dock = DockStyle.Top, BackColor = Theme.Back, Padding = new Padding(10, 6, 8, 0), WrapContents = false };

        _layout.Label = m => $"{m.DisplayNumber}  ·  {m.PortShort}";
        _layout.MonitorClicked += m => Select(m, scroll: true);

        Controls.Add(_cards);
        Controls.Add(_layout);
        Controls.Add(_scenesBar);
        Controls.Add(_toolbar);
        Controls.Add(_status);
        ApplySizes();
        DpiChanged += (_, _) =>
        {
            // Now on a screen with a different scale (after a drop, or a move by Windows). Unlock the
            // fitted size so the new bounds go through instead of fighting it, then rebuild at the new scale.
            MinimumSize = MaximumSize = Size.Empty;
            ApplySizes();
            if (!_scanning && Visible) BuildCards();
            BeginInvoke(() => { ApplySizes(); if (_cards.Controls.Count > 0) FitToCards(); });   // after WinForms' own rescale
        };

        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        _tray.ContextMenuStrip = new ContextMenuStrip();
        _tray.ContextMenuStrip.Opening += (_, _) => BuildTrayMenu();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        VisibleChanged += (_, _) => { if (!Visible) ReleaseUi(); };

        _poll.Tick += (_, _) => Poll();
        _displayChanged.Tick += (_, _) => { _displayChanged.Stop(); Rescan(); };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        HandleCreated += (_, _) => { ApplyPurpleFrame(); RegisterHotkeys(); Rescan(); _poll.Start(); };
        FormClosing += (_, e) => { if (!_exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
        CreateHandle();   // scan in the background while the app sits in the tray
    }

    void ApplySizes()
    {
        _toolbar.Height = D(46);
        _scenesBar.Height = D(46);
        _layout.Height = D(150);
        _status.Height = D(26);
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Fired on a system thread when monitors come and go or modes change; settle, then rescan once.
        BeginInvoke(() => { _displayChanged.Stop(); _displayChanged.Start(); });
    }

    // ---------------------------------------------------------------- window / tray lifetime
    bool _allowShow, _exiting;

    // Start hidden in the tray; the window only appears when asked for.
    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(_allowShow && value);

    void ExitApp() { _exiting = true; Close(); Application.Exit(); }

    // Purple caption bar and window outline (Windows 11 DWM attributes).
    void ApplyPurpleFrame()
    {
        int caption = ColorRef(Theme.Accent), border = ColorRef(Theme.AccentLight), text = ColorRef(Color.White);
        Native.DwmSetWindowAttribute(Handle, 35, ref caption, 4);
        Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
        Native.DwmSetWindowAttribute(Handle, 36, ref text, 4);
    }
    static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _poll.Stop();
        UnregisterHotkeys();
        _tray.Visible = false;
        _tray.Dispose();
        MonitorScanner.Release();
        base.OnFormClosed(e);
    }

    public void RestoreFromTray()
    {
        _allowShow = true;
        if (!Visible && !_scanning) BuildCards();
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);

    /// <summary>Hidden in the tray: drop the window's controls and hand memory back to Windows.</summary>
    void ClearCards()
    {
        _refreshCard.Clear();
        _cardFor.Clear();
        foreach (Control c in _cards.Controls.Cast<Control>().ToList()) c.Dispose();
        _cards.Controls.Clear();
    }

    /// <summary>Window hidden to the tray: drop the cards and give the memory back.</summary>
    void ReleaseUi()
    {
        ClearCards();
        GC.Collect();
        try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }
    }

    // ---------------------------------------------------------------- scanning and polling
    bool _scanning, _testing, _rescanAfterTest;
    Task _dimAfterScan = Task.CompletedTask;
    MonitorTestForm? _test;

    async void Rescan()
    {
        if (_testing) { _rescanAfterTest = true; return; }   // a scan would close the handles the test is using
        if (_scanning) return;
        _scanning = true;
        UseWaitCursor = true;
        _status.Text = "Scanning monitors over DDC/CI (a few seconds)...";
        var key = _selected?.InstanceKey;
        _monitors = await Task.Run(MonitorScanner.Scan);
        foreach (var m in _monitors.Where(m => m.HasHandle))
        {
            var s = _settings.For(m);
            if (m.InputsFromCaps) s.KnownInputs = m.Inputs.Select(b => (int)b).ToList();
            else m.Inputs = (s.KnownInputs.Count > 0 ? s.KnownInputs : new List<int> { 0x0F, 0x10, 0x11, 0x12 })
                            .Select(i => (byte)i).ToList();
            // Modern ports first, legacy VGA/DVI last.
            m.Inputs = m.Inputs.OrderBy(c => c is 0x01 or 0x03 or 0x04 ? 1 : 0).ThenBy(c => c).ToList();
        }
        _settings.Save();
        try { File.WriteAllText(Path.Combine(AppSettings.Folder, "scan.log"), MonitorScanner.Log.ToString()); } catch { }
        _selected = _monitors.FirstOrDefault(m => m.InstanceKey == key) ?? _monitors.FirstOrDefault(m => m.HasDdc);
        // A monitor test that was cut short leaves its brightness noted: put it back.
        var unrestored = Ddc.Where(m => _settings.For(m).TestBrightness != null).ToList();
        if (unrestored.Count > 0)
        {
            await Task.Run(() => MonitorTestForm.RestoreAll(_settings, unrestored));
            _settings.Save();
        }
        _scanning = false;
        UseWaitCursor = false;
        if (Visible) BuildCards();
        UpdateTray();
        _dimAfterScan = Task.Run(() => Features.DimTick(_settings, Ddc, DateTime.Now));
        await _dimAfterScan;
        int ddc = _monitors.Count(m => m.HasDdc);
        _status.Text = $"{_monitors.Count} displays in the Windows layout, {ddc} can switch inputs over DDC/CI.";
        if (!Visible) ReleaseUi();
    }

    bool _polling;

    /// <summary>Every 30 s: one input read per monitor (so the tray shows changes made elsewhere) and the dim schedule.</summary>
    async void Poll()
    {
        if (_scanning || _polling || _testing) return;
        _polling = true;
        var list = Ddc;
        var before = list.Select(m => m.CurrentInput).ToList();
        bool dimChanged = await Task.Run(() =>
        {
            foreach (var m in list.Where(x => !x.PoweredOff)) m.ReadInput();
            return Features.DimTick(_settings, list, DateTime.Now);
        });
        _polling = false;
        bool changed = dimChanged || !before.SequenceEqual(list.Select(m => m.CurrentInput));
        if (changed) { UpdateTray(); if (Visible) foreach (var r in _refreshCard.Values) r(); }
    }

    // ---------------------------------------------------------------- tray
    void UpdateTray()
    {
        var ordered = MonitorScanner.ByPosition(Ddc);
        var old = _inputsIcon;
        if (_settings.TrayShowsInputs && ordered.Count > 0)
        {
            _inputsIcon = Features.InputsIcon(SystemInformation.SmallIconSize, ordered);
            _tray.Icon = _inputsIcon;
        }
        else
        {
            _inputsIcon = null;
            _tray.Icon = _appTrayIcon;
        }
        old?.Dispose();
        var tip = "Z32 KVM\n" + string.Join("\n", ordered.Select(m =>
            $"{m.DisplayNumber}: {(m.PoweredOff ? "off" : m.CurrentInput >= 0 ? _settings.InputName(m, m.CurrentInput) : "?")}"));
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    void BuildTrayMenu()
    {
        var menu = _tray.ContextMenuStrip!;
        foreach (var item in menu.Items.Cast<ToolStripItem>().ToList()) item.Dispose();
        menu.Items.Clear();
        if (_testing)
        {
            // Everything else here could change the monitor under test.
            menu.Items.Add(new ToolStripMenuItem(_test != null ? "Stop the monitor test" : "Close the open monitor window first", null, (_, _) => _test?.StopTest()) { Enabled = _test != null });
            return;
        }
        if (_scanning) menu.Items.Add(new ToolStripMenuItem("Scanning monitors...") { Enabled = false });

        for (int i = 0; i < _settings.Scenes.Count; i++)
        {
            int idx = i;
            menu.Items.Add(new ToolStripMenuItem($"{i + 1} · {_settings.Scenes[i].Name}", null, (_, _) => ApplyScene(idx))
            { ShortcutKeyDisplayString = i < 9 ? $"Ctrl+Alt+{i + 1}" : "" });
        }
        if (_settings.Scenes.Count > 0) menu.Items.Add(new ToolStripSeparator());

        if (!_scanning)
            foreach (var m in Ddc)
            {
                var s = _settings.For(m);
                var now = m.PoweredOff ? "off" : m.CurrentInput >= 0 ? _settings.InputName(m, m.CurrentInput) : "?";
                var item = new ToolStripMenuItem($"{m.DisplayNumber} · {m.Model} · {m.PortShort}  —  {now}");
                foreach (var code in m.Inputs.Where(c => !s.HiddenInputs.Contains(c)))
                {
                    var mon = m; var c = code;
                    item.DropDownItems.Add(new ToolStripMenuItem(_settings.InputName(m, code), null,
                        (_, _) => SwitchInput(mon, c)) { Checked = code == m.CurrentInput });
                }
                var presets = m.ValuesFor(Monitor.ColorPreset);
                if (presets.Count > 0)
                {
                    var pm = new ToolStripMenuItem("Colour preset");
                    foreach (var p in presets)
                    {
                        var mon = m; var v = p;
                        pm.DropDownItems.Add(new ToolStripMenuItem(Features.PresetName(p), null, (_, _) => SetPreset(mon, v)) { Checked = p == m.PresetNow });
                    }
                    item.DropDownItems.Add(new ToolStripSeparator());
                    item.DropDownItems.Add(pm);
                }
                item.DropDownItems.Add(new ToolStripSeparator());
                var target = m;
                if (m.Supports(Monitor.Power))
                    item.DropDownItems.Add(m.PoweredOff ? "Turn on" : "Turn off (standby)", null, (_, _) => TogglePower(target));
                item.DropDownItems.Add("Identify", null, (_, _) => Identify(target));
                item.DropDownItems.Add(new ToolStripMenuItem("Test monitor…", null, (_, _) => TestMonitor(target)) { Enabled = !m.PoweredOff });
                item.DropDownItems.Add(new ToolStripMenuItem("Monitor menu…", null, (_, _) => OpenMenu(target)) { Enabled = !m.PoweredOff });
                menu.Items.Add(item);
            }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Night mode (warm colour)", null, (_, _) => ToggleNight()) { Checked = _settings.NightMode });
        menu.Items.Add(new ToolStripMenuItem($"Evening dim ({_settings.Dim.Start}–{_settings.Dim.End})", null, (_, _) =>
        {
            _settings.Dim.Enabled = !_settings.Dim.Enabled;
            _settings.Save();
            Poll();
        }) { Checked = _settings.Dim.Enabled });
        menu.Items.Add("Evening dim settings…", null, (_, _) => EditDim());
        menu.Items.Add(new ToolStripMenuItem("Show inputs on tray icon", null, (_, _) =>
        {
            _settings.TrayShowsInputs = !_settings.TrayShowsInputs;
            _settings.Save();
            UpdateTray();
        }) { Checked = _settings.TrayShowsInputs });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open window", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Refresh", null, (_, _) => Rescan());
        menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => Startup.Toggle()) { Checked = Startup.Enabled });
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
    }

    // ---------------------------------------------------------------- scenes and hotkeys
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;
    readonly List<int> _hotkeyFailed = new();

    void RegisterHotkeys()
    {
        UnregisterHotkeys();
        _hotkeyFailed.Clear();
        for (int i = 0; i < Math.Min(9, _settings.Scenes.Count); i++)
            if (!RegisterHotKey(Handle, i + 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)('1' + i)))
                _hotkeyFailed.Add(i + 1);
    }

    void UnregisterHotkeys()
    {
        for (int i = 1; i <= 9; i++) UnregisterHotKey(Handle, i);
    }

    protected override void WndProc(ref Message msg)
    {
        switch (msg.Msg)
        {
            case 0x0312: ApplyScene((int)msg.WParam - 1); break;   // WM_HOTKEY
            case 0x0231: _inSizeMove = true; ParkCards(); break;    // WM_ENTERSIZEMOVE: drag started
            case 0x02E0 when _inSizeMove:                          // WM_DPICHANGED mid-drag
                // Rescaling every control here froze the drag for about 330 ms at each screen border.
                // Keep the drag smooth and rescale once, when the window is dropped.
                _dpiChangedDuringMove = true;
                msg.Result = IntPtr.Zero;
                return;
            case 0x02E4 when _inSizeMove:                          // WM_GETDPISCALEDSIZE mid-drag
                msg.Result = IntPtr.Zero;                           // keep the current size; no measuring pass
                return;
            case 0x0016 when msg.WParam != IntPtr.Zero:            // WM_ENDSESSION: Windows or an installer is closing the app
                // Leave for real. The close that follows would only hide the window in the tray,
                // so an installer could never replace the running copy.
                base.WndProc(ref msg);
                ExitApp();
                return;
        }
        base.WndProc(ref msg);
        if (msg.Msg == 0x0232)                                      // WM_EXITSIZEMOVE: drag ended
        {
            _inSizeMove = false;
            bool dpiChanged = _dpiChangedDuringMove;
            _dpiChangedDuringMove = false;
            if (dpiChanged && GetDpiForWindow(Handle) != DeviceDpi) ClearCards();   // parked: cheap to drop
            UnparkCards();
            if (dpiChanged) ApplyDeferredDpi();
        }
    }

    bool _inSizeMove, _dpiChangedDuringMove;
    PictureBox? _cardsSnapshot;

    // While the window is dragged, a still picture stands in for the cards and the real card controls are
    // parked off the window. Windows then has nothing to notify when the window crosses to a screen
    // with a different scale, so the drag stays smooth.
    void ParkCards()
    {
        if (_cardsSnapshot != null || _cards.Controls.Count == 0 || !_cards.IsHandleCreated) return;
        var area = _cards.RectangleToScreen(_cards.ClientRectangle);
        if (area.Width <= 0 || area.Height <= 0) return;
        var shot = new Bitmap(area.Width, area.Height);
        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        _cardsSnapshot = new PictureBox { Image = shot, Bounds = _cards.Bounds, BackColor = Theme.Back };
        SuspendLayout();
        Controls.Add(_cardsSnapshot);
        _cardsSnapshot.BringToFront();
        Controls.Remove(_cards);
        ResumeLayout(false);
    }

    void UnparkCards()
    {
        if (_cardsSnapshot == null) return;
        SuspendLayout();
        Controls.Add(_cards);
        Controls.SetChildIndex(_cards, 0);   // front of the z-order, so it fills the space the bars leave
        Controls.Remove(_cardsSnapshot);
        ResumeLayout(true);
        _cardsSnapshot.Image?.Dispose();
        _cardsSnapshot.Dispose();
        _cardsSnapshot = null;
    }

    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Native.RECT rect);

    /// <summary>Replays the DPI change for the screen the window was dropped on, keeping its position.</summary>
    void ApplyDeferredDpi()
    {
        uint dpi = GetDpiForWindow(Handle);
        if (dpi == 0 || dpi == DeviceDpi || !GetWindowRect(Handle, out var r)) return;
        ClearCards();   // nothing for WinForms to rescale; the cards are rebuilt at the new size below
        var rect = Marshal.AllocHGlobal(Marshal.SizeOf<Native.RECT>());
        try
        {
            Marshal.StructureToPtr(r, rect, false);
            var m = Message.Create(Handle, 0x02E0, (IntPtr)(dpi | (dpi << 16)), rect);
            base.WndProc(ref m);   // raises DpiChanged, which rebuilds the cards
        }
        finally { Marshal.FreeHGlobal(rect); }
        // WinForms rescales the bars and puts back the old bounds after DpiChanged: set them again.
        ApplySizes();
        FitToCards();
    }

    async void ApplyScene(int index)
    {
        if (index < 0 || index >= _settings.Scenes.Count || _scanning || _testing) return;
        var scene = _settings.Scenes[index];
        var (done, missing) = await Task.Run(() => Features.ApplyScene(scene, Ddc));
        var msg = $"Scene \"{scene.Name}\": {done} monitor{(done == 1 ? "" : "s")} set" +
                  (missing.Count > 0 ? $", {missing.Count} not connected right now." : ".");
        _status.Text = msg;
        if (!Visible) _tray.ShowBalloonTip(2000, "Z32 KVM", msg, ToolTipIcon.None);
        UpdateTray();
        if (Visible) foreach (var r in _refreshCard.Values) r();
    }

    void SaveScene()
    {
        var monitors = Ddc.Where(m => m.CurrentInput >= 0 && !m.PoweredOff).ToList();
        if (monitors.Count == 0) { _status.Text = "No monitor inputs to save yet. Try Refresh."; return; }
        var picked = SceneDialog.Show(this, $"Scene {_settings.Scenes.Count + 1}",
            monitors.Select(m => $"{m.DisplayNumber} · {m.Model} → {_settings.InputName(m, m.CurrentInput)}").ToList());
        if (picked == null) return;
        var scene = new Scene { Name = picked.Value.name };
        foreach (var i in picked.Value.indexes) scene.Inputs[monitors[i].InstanceKey] = monitors[i].CurrentInput;
        if (scene.Inputs.Count == 0) return;
        _settings.Scenes.Add(scene);
        _settings.Save();
        RegisterHotkeys();
        BuildScenesBar();
        int n = _settings.Scenes.Count;
        _status.Text = n <= 9
            ? $"Saved scene \"{scene.Name}\". Run it from the tray or Ctrl+Alt+{n}" + (_hotkeyFailed.Contains(n) ? " (that hotkey is taken by another app)." : ".")
            : $"Saved scene \"{scene.Name}\". Run it from the tray (hotkeys cover scenes 1–9).";
    }

    void BuildScenesBar()
    {
        foreach (Control c in _scenesBar.Controls.Cast<Control>().ToList()) c.Dispose();
        _scenesBar.Controls.Clear();
        _scenesBar.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, D(9), D(6), 0), Text = "Scenes" });
        if (_settings.Scenes.Count == 0)
        {
            _scenesBar.Controls.Add(new Label
            {
                AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, D(9), 0, 0),
                Text = "Set the inputs you want, then Save scene. Scene 1 runs from Ctrl+Alt+1, scene 2 from Ctrl+Alt+2…",
            });
            return;
        }
        for (int i = 0; i < _settings.Scenes.Count; i++)
        {
            int idx = i;
            var b = MakeButton($"{i + 1} · {_settings.Scenes[i].Name}", (_, _) => ApplyScene(idx));
            b.Width = Math.Max(D(110), TextRenderer.MeasureText(b.Text, b.Font).Width + D(24));
            var menu = new ContextMenuStrip();
            menu.Items.Add("Rename…", null, (_, _) =>
            {
                var name = Prompt.Show(this, "Scene name:", _settings.Scenes[idx].Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                _settings.Scenes[idx].Name = name.Trim();
                _settings.Save();
                BuildScenesBar();
            });
            menu.Items.Add("Replace with current inputs", null, (_, _) =>
            {
                foreach (var m in Ddc.Where(m => _settings.Scenes[idx].Inputs.ContainsKey(m.InstanceKey) && m.CurrentInput >= 0))
                    _settings.Scenes[idx].Inputs[m.InstanceKey] = m.CurrentInput;
                _settings.Save();
                _status.Text = $"Scene \"{_settings.Scenes[idx].Name}\" updated to the current inputs.";
            });
            menu.Items.Add("Delete", null, (_, _) =>
            {
                _settings.Scenes.RemoveAt(idx);
                _settings.Save();
                RegisterHotkeys();
                BuildScenesBar();
            });
            b.ContextMenuStrip = menu;
            new ToolTip().SetToolTip(b, i < 9 ? $"Ctrl+Alt+{i + 1} · right-click to rename, update or delete" : "Right-click to rename, update or delete");
            _scenesBar.Controls.Add(b);
        }
    }

    // ---------------------------------------------------------------- night mode, dim, power, presets
    async void ToggleNight()
    {
        bool on = !_settings.NightMode;
        _status.Text = on ? "Turning night mode on..." : "Turning night mode off...";
        var list = Ddc;
        await Task.Run(() => { if (on) Features.NightOn(_settings, list); else Features.NightOff(_settings, list); });
        PaintNightButton();
        _status.Text = on ? "Night mode on: warm colour on every monitor that supports it." : "Night mode off: colour restored.";
        if (Visible) foreach (var r in _refreshCard.Values) r();
    }

    void PaintNightButton()
    {
        _nightButton.Text = _settings.NightMode ? "Night mode: on" : "Night mode";
        _nightButton.BackColor = _settings.NightMode ? Theme.Accent : Theme.Tile;
    }

    void EditDim()
    {
        if (DimDialog.Show(this, _settings.Dim))
        {
            _settings.Save();
            Poll();
            _status.Text = _settings.Dim.Enabled
                ? $"Evening dim on: {_settings.Dim.Level}% from {_settings.Dim.Start} to {_settings.Dim.End}."
                : "Evening dim off.";
        }
    }

    async void TogglePower(Monitor m)
    {
        bool turnOn = m.PoweredOff;
        bool ok = await Task.Run(() => turnOn ? Features.PowerOn(m) : Features.PowerOff(m));
        _status.Text = ok
            ? $"{m.DisplayNumber} · {m.Model} turned {(turnOn ? "on" : "off. Use Turn on here or its power button to wake it")}."
            : $"{m.DisplayNumber} · {m.Model} didn't accept the power command.";
        UpdateTray();
        if (Visible && _refreshCard.TryGetValue(m, out var r)) r();
    }

    /// <summary>Tests one monitor for fading, flicker and automatic dimming. Polling, scans and scenes wait until it's done.</summary>
    async void TestMonitor(Monitor m)
    {
        if (_testing || _scanning) return;
        _testing = true;
        TestRun? run = null;
        try
        {
            var others = Ddc.Where(x => x != m && !x.PoweredOff).ToList();
            if (TestDialogs.Setup(this, m, others) is not { } setup) return;
            while (_polling) await Task.Delay(50);
            await _dimAfterScan;
            using (_test = new MonitorTestForm(m, setup.compare, setup.seconds, _settings))
            {
                _test.ShowDialog(this);
                run = _test.Run;
            }
            _test = null;
            TestDialogs.Ask(this, run);
            TestDialogs.Result(this, run);
            _status.Text = $"{m.DisplayNumber} · {m.Model} tested. {run.Restore}";
        }
        finally
        {
            _test = null;
            _testing = false;
            bool again = _rescanAfterTest || (run != null && _monitors.Any(x => _settings.For(x).TestBrightness != null));
            _rescanAfterTest = false;
            if (again) Rescan();
            else if (Visible) foreach (var r in _refreshCard.Values) r();
        }
    }

    /// <summary>The monitor's settings as a window. Scans wait, because they'd close the handle it's using.</summary>
    void OpenMenu(Monitor m)
    {
        if (_testing || _scanning) return;
        _testing = true;
        try { using var f = new MonitorMenuForm(m, _settings); f.ShowDialog(this); }
        finally
        {
            _testing = false;
            UpdateTray();
            bool again = _rescanAfterTest;
            _rescanAfterTest = false;
            if (again) Rescan();
            else if (Visible) foreach (var r in _refreshCard.Values) r();
        }
    }

    async void SetPreset(Monitor m, byte value)
    {
        if (await Task.Run(() => m.TrySet(Monitor.ColorPreset, value))) m.PresetNow = value;
        _status.Text = $"{m.DisplayNumber} · {m.Model} colour preset: {Features.PresetName(value)}.";
        if (Visible && _refreshCard.TryGetValue(m, out var r)) r();
    }

    static void SetPercent(Monitor m, byte code, int percent)
    {
        int max = code == Monitor.Brightness ? m.BrightnessMax : m.ContrastMax;
        int value = (int)Math.Round(percent / 100.0 * max);
        if (m.TrySet(code, value))
        {
            if (code == Monitor.Brightness) m.BrightnessNow = value; else m.ContrastNow = value;
        }
    }

    /// <summary>DDC writes are slow: send the slider value 150 ms after it stops moving, off the UI thread.</summary>
    internal static void Debounce(TrackBar bar, Action<int> apply)
    {
        var t = new System.Windows.Forms.Timer { Interval = 150 };
        t.Tick += (_, _) => { t.Stop(); int v = bar.Value; Task.Run(() => apply(v)); };
        bar.ValueChanged += (_, _) => { if (bar.Focused || bar.Capture) { t.Stop(); t.Start(); } };
        bar.Disposed += (_, _) => t.Dispose();
    }

    // ---------------------------------------------------------------- cards
    void BuildCards()
    {
        _cards.SuspendLayout();
        ClearCards();
        foreach (var m in Ddc)
        {
            var card = BuildCard(m);
            _cardFor[m] = card;
            _cards.Controls.Add(card);
        }
        _cards.ResumeLayout();
        _layout.Monitors = _monitors;
        BuildScenesBar();
        PaintNightButton();
        var withBrightness = Ddc.Where(m => m.BrightnessNow >= 0).ToList();
        if (withBrightness.Count > 0)
            _allBrightness.Value = Math.Clamp((int)withBrightness.Average(m => m.BrightnessNow * 100.0 / m.BrightnessMax), 0, 100);
        FitToCards();
        Select(_selected, scroll: false);
    }

    // Two cards per row, and the window shrinks or grows to show them all without scrolling.
    void FitToCards()
    {
        var cards = _cards.Controls.Cast<Control>().ToList();
        if (cards.Count == 0) return;
        int cols = Math.Min(2, cards.Count);
        int cellW = cards[0].Width + cards[0].Margin.Horizontal;
        int rowsH = 0;
        for (int i = 0; i < cards.Count; i += cols)
            rowsH += cards.Skip(i).Take(cols).Max(c => c.Height + c.Margin.Vertical);
        int width = Math.Max(cols * cellW + _cards.Padding.Horizontal + D(2), _toolbar.GetPreferredSize(Size.Empty).Width + D(16));
        int height = _toolbar.Height + _scenesBar.Height + _layout.Height + rowsH + _cards.Padding.Vertical + _status.Height + D(2);
        var work = Screen.FromControl(this).WorkingArea;
        _cards.AutoScroll = height > work.Height - D(40);
        MinimumSize = MaximumSize = Size.Empty;
        ClientSize = new Size(width + (_cards.AutoScroll ? SystemInformation.VerticalScrollBarWidth : 0),
                              Math.Min(height, work.Height - D(40)));
        MinimumSize = Size;
        MaximumSize = Size;
        MaximizeBox = false;
    }

    void Select(Monitor? m, bool scroll)
    {
        _selected = m;
        _layout.Highlight = m;
        _layout.Invalidate();
        foreach (var (mon, card) in _cardFor)
        {
            var bg = mon == m ? Theme.CardSelected : Theme.Card;
            card.BackColor = bg;
            foreach (var bar in Descendants(card).OfType<TrackBar>()) bar.BackColor = bg;
            if (mon == m && scroll) _cards.ScrollControlIntoView(card);
        }
    }

    static IEnumerable<Control> Descendants(Control c)
    {
        foreach (Control child in c.Controls)
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    Panel BuildCard(Monitor m)
    {
        int W = D(460);
        var s = _settings.For(m);
        var card = new Panel { Width = W, Margin = new Padding(8), BackColor = Theme.Card };
        card.Click += (_, _) => Select(m, false);

        var mini = new LayoutView
        {
            Location = new Point(D(14), D(14)), Size = new Size(D(120), D(72)), Compact = true,
            Monitors = _monitors, Highlight = m, BackColor = Theme.Panel,
        };
        mini.MonitorClicked += _ => Select(m, false);
        card.Controls.Add(mini);

        // Display number big and purple, exact model smaller and green beside it.
        var titleRow = new FlowLayoutPanel
        {
            Location = new Point(D(144), D(6)), Size = new Size(W - D(160), D(36)), WrapContents = false, BackColor = Color.Transparent,
        };
        titleRow.Controls.Add(new Label
        {
            AutoSize = true, Margin = Padding.Empty, Font = new Font("Segoe UI Semibold", 16f),
            ForeColor = Theme.AccentLight, Text = m.DisplayNumber.ToString(),
        });
        titleRow.Controls.Add(new Label
        {
            AutoSize = true, Margin = new Padding(D(2), D(10), 0, 0), Font = new Font("Segoe UI Semibold", 11f),
            ForeColor = Theme.Good, Text = m.Model,
        });
        card.Controls.Add(titleRow);
        card.Controls.Add(new Label
        {
            Location = new Point(D(148), D(44)), AutoSize = true, MaximumSize = new Size(W - D(156), 0),
            Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.AccentLight,
            Text = $"{m.PortShort}{(m.Port != null ? $" on {m.Port.Gpu}" : "")} · {m.ModeText}",
        });
        card.Controls.Add(new Label
        {
            Location = new Point(D(148), D(68)), AutoSize = true, MaximumSize = new Size(W - D(156), 0), ForeColor = Theme.Muted,
            Text = $"{PositionText(m)}{(m.Primary ? " · main display" : "")}",
        });

        var now = new Label
        {
            Location = new Point(D(14), D(98)), AutoSize = true, MaximumSize = new Size(W - D(28), 0),
            Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Good,
        };
        card.Controls.Add(now);

        var inputs = new FlowLayoutPanel
        {
            Location = new Point(D(10), D(124)), AutoSize = true, MaximumSize = new Size(W - D(20), 0),
            Width = W - D(20), BackColor = Color.Transparent,
        };
        card.Controls.Add(inputs);

        // Brightness and contrast, side by side.
        Label bLabel = SmallLabel(""), cLabel = SmallLabel("");
        TrackBar bBar = Slider(m.BrightnessMax), cBar = Slider(m.ContrastMax);
        bBar.Width = cBar.Width = (W - D(48)) / 2;
        Debounce(bBar, v => { if (m.TrySet(Monitor.Brightness, v)) m.BrightnessNow = v; });
        Debounce(cBar, v => { if (m.TrySet(Monitor.Contrast, v)) m.ContrastNow = v; });
        bBar.ValueChanged += (_, _) => bLabel.Text = $"Brightness {bBar.Value * 100 / Math.Max(1, m.BrightnessMax)}%";
        cBar.ValueChanged += (_, _) => cLabel.Text = $"Contrast {cBar.Value * 100 / Math.Max(1, m.ContrastMax)}%";
        bool hasB = m.BrightnessNow >= 0, hasC = m.ContrastNow >= 0;
        bBar.Enabled = hasB; cBar.Enabled = hasC;

        // Colour preset, scale and orientation.
        Label pLabel = SmallLabel("Colour preset"), sLabel = SmallLabel("Scale"), oLabel = SmallLabel("Orientation");
        int comboW = (W - D(56)) / 3;
        var preset = Combo(comboW); var scale = Combo(comboW); var orient = Combo(comboW);
        var presetCodes = m.ValuesFor(Monitor.ColorPreset);
        foreach (var p in presetCodes) preset.Items.Add(Features.PresetName(p));
        preset.Enabled = presetCodes.Count > 0;
        int[] scales = m.Scale?.options ?? Array.Empty<int>();
        foreach (var v in scales) scale.Items.Add($"{v}%");
        scale.Enabled = scales.Length > 0;
        orient.Items.AddRange(DisplayModes.OrientationNames);
        orient.Enabled = m.Orientation >= 0;

        bool loading = true;
        preset.SelectedIndexChanged += (_, _) => { if (!loading && preset.SelectedIndex >= 0) SetPreset(m, presetCodes[preset.SelectedIndex]); };
        scale.SelectedIndexChanged += (_, _) =>
        {
            if (loading || scale.SelectedIndex < 0) return;
            _status.Text = DisplayModes.SetScale(m.GdiName, scales[scale.SelectedIndex])
                ? $"{m.DisplayNumber} · {m.Model} scale set to {scales[scale.SelectedIndex]}%."
                : $"Windows didn't accept that scale for {m.DisplayNumber} · {m.Model}.";
        };
        orient.SelectedIndexChanged += (_, _) =>
        {
            if (loading || orient.SelectedIndex < 0 || orient.SelectedIndex == m.Orientation) return;
            ChangeOrientation(m, orient.SelectedIndex);
        };

        // Yellow, small: colour and driver details (window only).
        var info = new Label
        {
            AutoSize = true, MaximumSize = new Size(W - D(28), 0), ForeColor = Theme.Yellow, Font = new Font("Segoe UI", 8.5f),
            Text = string.Join("  ·  ", new[]
            {
                m.Port?.ColorMode ?? "", m.Gsync, $"Profile: {m.Profile}", m.Driver.Length > 0 ? $"Driver: {m.Driver}" : "",
            }.Where(x => x.Length > 0)),
        };

        var power = MakeButton(m.PoweredOff ? "Turn on" : "Turn off", (_, _) => TogglePower(m));
        power.Width = D(110);
        power.Visible = m.Supports(Monitor.Power);
        var id = MakeButton("Identify", (_, _) => Identify(m));
        id.Width = D(110);

        var test = MakeButton("Test…", (_, _) => TestMonitor(m));
        var osd = MakeButton("Menu…", (_, _) => OpenMenu(m));
        foreach (var b in new[] { power, id, test, osd }) b.Width = (W - D(28) - 3 * D(8)) / 4;

        card.Controls.AddRange(new Control[] { bLabel, cLabel, bBar, cBar, pLabel, sLabel, oLabel, preset, scale, orient, info, power, id, test, osd });

        void Refresh()
        {
            loading = true;
            now.Text = m.PoweredOff ? "●  Turned off from Z32 KVM"
                : m.CurrentInput >= 0 ? $"●  Now showing: {_settings.InputName(m, m.CurrentInput)}"
                : "●  Current input unknown (monitor didn't answer)";
            now.ForeColor = m.PoweredOff ? Theme.Muted : Theme.Good;
            foreach (Control c in inputs.Controls.Cast<Control>().ToList()) c.Dispose();
            inputs.Controls.Clear();
            foreach (var code in m.Inputs.Where(c => !s.HiddenInputs.Contains(c) || c == m.CurrentInput))
            {
                var b = MakeButton(_settings.InputName(m, code), (_, _) => SwitchInput(m, code));
                b.Width = (W - D(40)) / 2;
                if (code == m.CurrentInput) { b.BackColor = Theme.Accent; b.FlatAppearance.BorderColor = Theme.AccentLight; }
                var menu = new ContextMenuStrip();
                menu.Items.Add("Rename…", null, (_, _) =>
                {
                    var name = Prompt.Show(this, $"Name for {MonitorScanner.DefaultInputName(code)} on {m.DisplayNumber} · {m.Model}:",
                                           _settings.InputName(m, code));
                    if (name == null) return;
                    if (string.IsNullOrWhiteSpace(name)) s.InputNames.Remove(code.ToString());
                    else s.InputNames[code.ToString()] = name.Trim();
                    _settings.Save();
                    Refresh();
                });
                menu.Items.Add("Hide this input", null, (_, _) => { s.HiddenInputs.Add(code); _settings.Save(); Refresh(); });
                if (m.Inputs.Any(c => s.HiddenInputs.Contains(c)))
                    menu.Items.Add("Show hidden inputs", null, (_, _) => { s.HiddenInputs.Clear(); _settings.Save(); Refresh(); });
                b.ContextMenuStrip = menu;
                inputs.Controls.Add(b);
            }
            if (hasB) bBar.Value = Math.Clamp(m.BrightnessNow, 0, bBar.Maximum);
            if (hasC) cBar.Value = Math.Clamp(m.ContrastNow, 0, cBar.Maximum);
            bLabel.Text = hasB ? $"Brightness {bBar.Value * 100 / Math.Max(1, m.BrightnessMax)}%" : "Brightness (not supported)";
            cLabel.Text = hasC ? $"Contrast {cBar.Value * 100 / Math.Max(1, m.ContrastMax)}%" : "Contrast (not supported)";
            preset.SelectedIndex = presetCodes.IndexOf((byte)Math.Max(0, m.PresetNow));
            scale.SelectedIndex = m.Scale is { } sc ? Array.IndexOf(scales, sc.current) : -1;
            orient.SelectedIndex = m.Orientation;
            power.Text = m.PoweredOff ? "Turn on" : "Turn off";
            test.Enabled = osd.Enabled = !m.PoweredOff;
            loading = false;

            // Lay the lower rows out under however many input buttons there are.
            int y = inputs.Top + inputs.GetPreferredSize(new Size(W - D(20), 0)).Height + D(10);
            bLabel.Location = new Point(D(14), y);
            cLabel.Location = new Point(D(24) + bBar.Width, y);
            bBar.Location = new Point(D(10), y + D(18));
            cBar.Location = new Point(D(20) + bBar.Width, y + D(18));
            y += D(56);
            pLabel.Location = new Point(D(14), y);
            sLabel.Location = new Point(D(14) + comboW + D(14), y);
            oLabel.Location = new Point(D(14) + 2 * (comboW + D(14)), y);
            preset.Location = new Point(D(14), y + D(20));
            scale.Location = new Point(D(14) + comboW + D(14), y + D(20));
            orient.Location = new Point(D(14) + 2 * (comboW + D(14)), y + D(20));
            y += D(58);
            info.Location = new Point(D(14), y);
            y += TextRenderer.MeasureText(info.Text, info.Font, new Size(W - D(28), int.MaxValue), TextFormatFlags.WordBreak).Height + D(10);
            id.Location = new Point(W - id.Width - D(14), y);
            power.Location = new Point(id.Left - power.Width - D(8), y);
            test.Location = new Point((power.Visible ? power.Left : id.Left) - test.Width - D(8), y);
            osd.Location = new Point(test.Left - osd.Width - D(8), y);
            card.Height = y + D(34) + D(14);
        }
        _refreshCard[m] = Refresh;
        Refresh();
        return card;
    }

    Label SmallLabel(string text) => new() { AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), Text = text };

    TrackBar Slider(int max) => new()
    {
        Minimum = 0, Maximum = Math.Max(1, max), TickStyle = TickStyle.None, BackColor = Theme.Card, AutoSize = false, Height = D(30),
    };

    ComboBox Combo(int width) => new()
    {
        Width = width, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Panel, ForeColor = Theme.Text,
    };

    /// <summary>
    /// Snaps the Windows layout so screens that almost touch really touch and nearly-aligned edges line up.
    /// Small gaps there leave an invisible wall the mouse can't cross.
    /// </summary>
    void AlignScreens()
    {
        var screens = _monitors.Select(m => (m.GdiName, m.Bounds, m.Primary)).ToList();
        var moves = DisplayModes.AlignedPositions(screens);
        if (moves.Count == 0)
        {
            _status.Text = "Screens already line up: every shared edge touches.";
            return;
        }
        var before = _monitors.Where(m => moves.ContainsKey(m.GdiName)).ToDictionary(m => m.GdiName, m => m.Bounds.Location);
        if (!DisplayModes.SetPositions(moves))
        {
            _status.Text = "Windows didn't accept the new layout. Nothing was changed.";
            DisplayModes.SetPositions(before);
            return;
        }
        string names = string.Join(", ", _monitors.Where(m => moves.ContainsKey(m.GdiName)).Select(m => m.DisplayNumber.ToString()));
        // Like Windows Settings: put it back unless the user confirms within 15 seconds.
        if (KeepDialog.Show(this, $"Screens lined up (moved {names}). Keep this layout?"))
            _status.Text = $"Screens lined up: moved {names} so every shared edge touches.";
        else
        {
            DisplayModes.SetPositions(before);
            _status.Text = "Layout put back the way it was.";
        }
    }

    void ChangeOrientation(Monitor m, int orientation)
    {
        int before = m.Orientation;
        if (!DisplayModes.SetOrientation(m.GdiName, orientation))
        {
            _status.Text = $"Windows didn't accept that orientation for {m.DisplayNumber} · {m.Model}.";
            return;
        }
        // Like Windows Settings: put it back unless the user confirms within 15 seconds.
        if (!KeepDialog.Show(this, $"Keep {DisplayModes.OrientationNames[orientation].ToLowerInvariant()} on {m.DisplayNumber} · {m.Model}?"))
            DisplayModes.SetOrientation(m.GdiName, before);
    }

    void SwitchInput(Monitor m, byte code)
    {
        Select(m, false);
        var name = _settings.InputName(m, code);
        if (!m.SetInput(code))
        {
            _status.Text = $"{m.DisplayNumber} · {m.Model} ({m.PortShort}) didn't accept the switch to {name}. Try Refresh.";
            return;
        }
        _status.Text = $"{m.DisplayNumber} · {m.Model} ({m.PortShort}) switched to {name}.";
        UpdateTray();
        if (Visible && _refreshCard.TryGetValue(m, out var r)) r();
    }

    void Identify(Monitor m)
    {
        var inputName = m.CurrentInput >= 0 ? _settings.InputName(m, m.CurrentInput) : "";
        new IdentifyOverlay(m.Bounds, $"{m.DisplayNumber} · {m.Model}", m.Port?.Long ?? "GPU port unknown", inputName).Show();
    }

    string PositionText(Monitor m)
    {
        if (_monitors.Count < 2) return "only display";
        var all = _monitors.Select(x => x.Bounds).Aggregate(Rectangle.Union);
        double cx = (m.Bounds.Left + m.Bounds.Right) / 2.0, cy = (m.Bounds.Top + m.Bounds.Bottom) / 2.0;
        double fx = (cx - all.Left) / all.Width, fy = (cy - all.Top) / all.Height;
        bool stacked = _monitors.Any(o => o != m && (o.Bounds.Bottom <= m.Bounds.Top + 50 || o.Bounds.Top >= m.Bounds.Bottom - 50));
        var h = fx < 0.4 ? "left" : fx > 0.6 ? "right" : "center";
        var v = !stacked ? "" : fy < 0.5 ? "top " : "bottom ";
        return $"{v}{h}".Trim();
    }

    Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text, AutoSize = false, Height = D(34), Width = D(120), FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Tile, ForeColor = Theme.Text, Margin = new Padding(4), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Theme.Border;
        b.Click += onClick;
        return b;
    }

    static Icon LoadIcon(Size size)
    {
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream("icon.ico")!;
        return new Icon(s, size);
    }
}

/// <summary>Big label shown on one physical screen so you can see which monitor is which.</summary>
sealed class IdentifyOverlay : Form
{
    public IdentifyOverlay(Rectangle screen, string name, string port, string input)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Accent;
        var size = new Size(Math.Min(640, screen.Width - 40), Math.Min(340, screen.Height - 40));
        Bounds = new Rectangle(screen.X + (screen.Width - size.Width) / 2, screen.Y + (screen.Height - size.Height) / 2,
                               size.Width, size.Height);
        var label = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", Math.Min(44, size.Height / 7), GraphicsUnit.Pixel),
            Text = $"{name}\n{port}{(input.Length > 0 ? "  ·  " + input : "")}",
        };
        label.Click += (_, _) => Close();
        Controls.Add(label);
        var t = new System.Windows.Forms.Timer { Interval = 3000 };
        t.Tick += (_, _) => { t.Dispose(); Close(); };
        t.Start();
    }

    protected override bool ShowWithoutActivation => true;
}

/// <summary>Small dark dialogs, sized in 96-dpi units and scaled by WinForms.</summary>
static class DialogBase
{
    public static Form New(string title, int w, int h) => new()
    {
        AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi,
        Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
        StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(w, h), ShowInTaskbar = false,
        BackColor = Theme.Card, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9.5f),
    };

    public static Button Button(string text, DialogResult result, int x, int y) =>
        new() { Text = text, DialogResult = result, Location = new Point(x, y), Width = 84, Height = 30, FlatStyle = FlatStyle.Flat };
}

static class Prompt
{
    public static string? Show(IWin32Window owner, string question, string value)
    {
        using var f = DialogBase.New("Z32 KVM", 380, 120);
        var q = new Label { Text = question, Location = new Point(12, 12), Size = new Size(356, 22) };
        var box = new TextBox { Text = value, Location = new Point(12, 40), Width = 356, BackColor = Theme.Panel, ForeColor = Theme.Text };
        var ok = DialogBase.Button("Save", DialogResult.OK, 192, 78);
        var cancel = DialogBase.Button("Cancel", DialogResult.Cancel, 284, 78);
        f.Controls.AddRange(new Control[] { q, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}

static class SceneDialog
{
    /// <summary>Name the scene and tick which monitors it sets.</summary>
    public static (string name, List<int> indexes)? Show(IWin32Window owner, string defaultName, List<string> monitors)
    {
        int listH = Math.Min(200, 24 * monitors.Count + 8);
        using var f = DialogBase.New("Save scene", 400, 130 + listH);
        var q = new Label { Text = "Scene name:", Location = new Point(12, 12), AutoSize = true };
        var box = new TextBox { Text = defaultName, Location = new Point(12, 34), Width = 376, BackColor = Theme.Panel, ForeColor = Theme.Text };
        var hint = new Label { Text = "Monitors this scene sets (to the input shown):", Location = new Point(12, 66), AutoSize = true, ForeColor = Theme.Muted };
        var list = new CheckedListBox
        {
            Location = new Point(12, 88), Size = new Size(376, listH), BackColor = Theme.Panel, ForeColor = Theme.Text,
            BorderStyle = BorderStyle.None, CheckOnClick = true,
        };
        foreach (var m in monitors) list.Items.Add(m, true);
        var ok = DialogBase.Button("Save", DialogResult.OK, 212, 96 + listH);
        var cancel = DialogBase.Button("Cancel", DialogResult.Cancel, 304, 96 + listH);
        f.Controls.AddRange(new Control[] { q, box, hint, list, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK || string.IsNullOrWhiteSpace(box.Text)) return null;
        return (box.Text.Trim(), list.CheckedIndices.Cast<int>().ToList());
    }
}

static class DimDialog
{
    public static bool Show(IWin32Window owner, DimSettings d)
    {
        using var f = DialogBase.New("Evening dim", 340, 200);
        var on = new CheckBox { Text = "Dim every monitor in the evening", Checked = d.Enabled, Location = new Point(12, 12), AutoSize = true };
        DateTimePicker Time(string value, int x) => new()
        {
            Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 80, Location = new Point(x, 64),
            Value = DateTime.Today + (TimeSpan.TryParse(value, out var t) ? t : TimeSpan.Zero),
        };
        var fromL = new Label { Text = "From", Location = new Point(12, 44), AutoSize = true, ForeColor = Theme.Muted };
        var toL = new Label { Text = "Until", Location = new Point(110, 44), AutoSize = true, ForeColor = Theme.Muted };
        var levelL = new Label { Text = "Brightness while dimmed (%)", Location = new Point(208, 44), AutoSize = true, ForeColor = Theme.Muted };
        var from = Time(d.Start, 12);
        var to = Time(d.End, 110);
        var level = new NumericUpDown { Minimum = 0, Maximum = 100, Value = Math.Clamp(d.Level, 0, 100), Width = 70, Location = new Point(208, 64) };
        var note = new Label
        {
            Text = "Each monitor goes back to its own brightness when the dim ends.",
            Location = new Point(12, 104), Size = new Size(316, 36), ForeColor = Theme.Muted,
        };
        var ok = DialogBase.Button("Save", DialogResult.OK, 152, 156);
        var cancel = DialogBase.Button("Cancel", DialogResult.Cancel, 244, 156);
        f.Controls.AddRange(new Control[] { on, fromL, toL, levelL, from, to, level, note, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK) return false;
        d.Enabled = on.Checked;
        d.Start = from.Value.ToString("HH:mm");
        d.End = to.Value.ToString("HH:mm");
        d.Level = (int)level.Value;
        return true;
    }
}

static class KeepDialog
{
    /// <summary>Returns true if the user keeps the change; reverts automatically after 15 seconds.</summary>
    public static bool Show(IWin32Window owner, string question)
    {
        using var f = DialogBase.New("Z32 KVM", 360, 110);
        int left = 15;
        var q = new Label { Text = question, Location = new Point(12, 12), Size = new Size(336, 22) };
        var count = new Label { Text = $"Reverting in {left} s", Location = new Point(12, 38), AutoSize = true, ForeColor = Theme.Muted };
        var keep = DialogBase.Button("Keep", DialogResult.OK, 172, 70);
        var revert = DialogBase.Button("Revert", DialogResult.Cancel, 264, 70);
        f.Controls.AddRange(new Control[] { q, count, keep, revert });
        f.AcceptButton = keep;
        f.CancelButton = revert;
        using var t = new System.Windows.Forms.Timer { Interval = 1000 };
        t.Tick += (_, _) => { if (--left <= 0) f.DialogResult = DialogResult.Cancel; else count.Text = $"Reverting in {left} s"; };
        t.Start();
        return f.ShowDialog(owner) == DialogResult.OK;
    }
}
