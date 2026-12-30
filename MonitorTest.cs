// Z32 KVM by soybean_alien
using System.Diagnostics;

namespace Z32KVM;

/// <summary>Full-screen test picture: all white, or black with a white box for the dark scene.</summary>
class TestScreen : Form
{
    readonly Rectangle _screen;
    bool _dark;

    public TestScreen(Rectangle screen, string caption)
    {
        _screen = screen;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.White;
        DoubleBuffered = true;
        KeyPreview = true;
        Bounds = screen;
        Text = caption;
        Font = new Font("Segoe UI", Math.Clamp(Math.Min(screen.Width, screen.Height) / 60f, 14, 34), GraphicsUnit.Pixel);
        DpiChanged += (_, e) => e.Cancel = true;      // sized in real pixels already
        Shown += (_, _) => Bounds = _screen;
    }

    public bool Dark
    {
        get => _dark;
        set { _dark = value; BackColor = value ? Color.Black : Color.White; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_dark)
        {
            int side = Math.Min(ClientSize.Width, ClientSize.Height) / 5;
            e.Graphics.FillRectangle(Brushes.White, (ClientSize.Width - side) / 2, (ClientSize.Height - side) / 4, side, side);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, new Point(Font.Height, Font.Height), Color.Gray);
    }
}

/// <summary>
/// Runs the test on one monitor: brightness steps, a dark scene, then a white screen watched for fading.
/// A second monitor can show the same picture for comparison. Only brightness is changed, and it's put back.
/// </summary>
sealed class MonitorTestForm : TestScreen
{
    static readonly int[] Levels = { 100, 75, 50, 25, 0 };

    readonly Monitor _target;
    readonly Monitor? _compare;
    readonly AppSettings _settings;
    readonly CancellationTokenSource _stop = new();
    readonly Stopwatch _clock = new();
    readonly Label _title = new(), _live = new();
    readonly Panel _panel;
    TestScreen? _other;
    TestPhase _phase = TestPhase.Steps;
    bool _done;

    public TestRun Run { get; }

    public MonitorTestForm(Monitor target, Monitor? compare, int watchSeconds, AppSettings settings)
        : base(target.Bounds, $"Testing {target.DisplayNumber} · {target.Model}")
    {
        _target = target;
        _compare = compare;
        _settings = settings;
        Run = new TestRun
        {
            MonitorName = target.Name, Connection = target.Port?.Long ?? "GPU port unknown", Mode = target.ModeText,
            ColorMode = target.Port?.ColorMode ?? "", CompareName = compare?.Name, NightMode = settings.NightMode,
            WatchSeconds = watchSeconds, BrightnessMax = target.BrightnessMax,
        };
        _panel = BuildPanel(compare?.Bounds ?? target.Bounds);
        if (compare == null) Controls.Add(_panel);
        Shown += async (_, _) => await RunAsync();
        FormClosing += (_, e) =>
        {
            // Alt+F4 stops the test first, so the brightness is put back before the window goes.
            if (_done || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            _stop.Cancel();
        };
    }

    // The controls go on the comparison screen when there is one, so they stay readable if the tested one goes dark.
    Panel BuildPanel(Rectangle screen)
    {
        int u = Font.Height;
        int width = Math.Min(u * 34, screen.Width - u * 2), gap = u / 2;
        var p = new Panel { BackColor = Theme.Card, Size = new Size(width, u * 9) };
        p.Location = new Point((screen.Width - width) / 2, screen.Height - p.Height - u * 3);
        _title.SetBounds(u, gap, width - u * 2, u * 3);
        _title.ForeColor = Theme.Text;
        _live.SetBounds(u, gap + u * 3, width - u * 2, u + gap);
        _live.ForeColor = Theme.Good;
        int bw = (width - u * 2 - gap * 2) / 3;
        Button Make(string text, int i, Action click)
        {
            var b = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, BackColor = Theme.Tile, ForeColor = Theme.Text, TabStop = false,
                Bounds = new Rectangle(u + i * (bw + gap), gap + u * 5, bw, u * 2 + gap), Cursor = Cursors.Hand,
            };
            b.FlatAppearance.BorderColor = Theme.Border;
            b.Click += (_, _) => click();
            return b;
        }
        p.Controls.AddRange(new Control[]
        {
            _title, _live,
            Make("It got darker (D)", 0, () => Mark(false)),
            Make("It flickered (F)", 1, () => Mark(true)),
            Make("Stop (Esc)", 2, _stop.Cancel),
        });
        return p;
    }

    void Mark(bool flicker)
    {
        if (_done || !_clock.IsRunning) return;
        Run.Marks.Add(new TestMark(_clock.Elapsed.TotalSeconds, _phase, flicker));
        _live.Text = flicker ? "Marked: flicker" : "Marked: darker";
    }

    public void StopTest() => _stop.Cancel();

    protected override bool ProcessCmdKey(ref Message msg, Keys key) => HandleKey(key) || base.ProcessCmdKey(ref msg, key);

    bool HandleKey(Keys key)
    {
        switch (key)
        {
            case Keys.Escape: _stop.Cancel(); return true;
            case Keys.D: Mark(false); return true;
            case Keys.F: Mark(true); return true;
            default: return false;
        }
    }

    // ---------------------------------------------------------------- the test
    async Task RunAsync()
    {
        if (_compare != null)
        {
            _other = new TestScreen(_compare.Bounds, $"Comparing with {_compare.DisplayNumber} · {_compare.Model}");
            _other.Controls.Add(_panel);
            _other.KeyDown += (_, e) => { if (HandleKey(e.KeyCode)) e.Handled = e.SuppressKeyPress = true; };
            _other.FormClosing += (_, e) =>
            {
                if (_done || e.CloseReason == CloseReason.WindowsShutDown) return;
                e.Cancel = true;
                _stop.Cancel();
            };
            _other.Show(this);
        }
        // Keep Windows from dimming or sleeping the screens halfway through.
        Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_DISPLAY_REQUIRED | Native.ES_SYSTEM_REQUIRED);
        _clock.Start();
        var ct = _stop.Token;
        try
        {
            Say("Reading the monitor's settings, including any eco or auto-dim ones...");
            Run.Before = await Task.Run(() => ReadAll(_target, ct), ct);
            ReadDetails();
            bool canSet = await SaveOriginals();

            if (canSet)
                foreach (int percent in Levels)
                {
                    Say($"Brightness steps: {percent}%. Each step should look dimmer than the last, without flicker.");
                    int value = Scale(_target, percent);
                    bool ok = await SetAll(percent);
                    await Task.Delay(2500, ct);
                    var s = await Sample(TestPhase.Steps);
                    Run.Steps.Add(new TestStep(percent, value, ok, s.Brightness));
                }

            if (canSet) await SetAll(100);
            SetDark(true);
            _phase = TestPhase.DarkScene;
            Say("Dark scene. Watch the white box: if it slowly dims here, dynamic contrast (DCR) or eco is probably on. Press D if it does.");
            for (int i = 0; i < 12; i++) { await Task.Delay(1000, ct); await Sample(TestPhase.DarkScene); }

            SetDark(false);
            _phase = TestPhase.Watch;
            await Task.Delay(1500, ct);
            double start = _clock.Elapsed.TotalSeconds;
            while (_clock.Elapsed.TotalSeconds - start < Run.WatchSeconds)
            {
                var left = TimeSpan.FromSeconds(Math.Max(0, Run.WatchSeconds - (_clock.Elapsed.TotalSeconds - start)));
                Say($"White screen{(canSet ? " at 100%" : "")}, {left:m\\:ss} left. Press D if it gets darker, F if it flickers. " +
                    "If it does, open the monitor's own menu and see whether the menu fades too.");
                await Sample(TestPhase.Watch);
                await Task.Delay(1000, ct);
            }
            Say("Checking whether any setting changed...");
            Run.After = await Task.Run(() => ReadAll(_target, ct), ct);
        }
        catch (OperationCanceledException) { Run.StoppedEarly = true; }
        catch (Exception ex) { Run.StoppedEarly = true; Run.Error = ex.Message; }
        finally
        {
            Say("Putting the brightness back...");
            Run.Restore = await Task.Run(() => RestoreAll(_settings, Tested))
                ? (Run.OriginalBrightness is { } b ? $"Brightness was put back to {b * 100 / Math.Max(1, _target.BrightnessMax)}%." : "Brightness wasn't changed.")
                : "Brightness couldn't be put back yet. Z32 KVM tries again each time it scans, or click Refresh.";
            _settings.Save();
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
            _done = true;
            _other?.Close();
            Close();
        }
    }

    List<Monitor> Tested => _compare == null ? new() { _target } : new() { _target, _compare };

    void Say(string text) => _title.Text = text;
    void SetDark(bool dark) { Dark = dark; if (_other != null) _other.Dark = dark; }
    static int Scale(Monitor m, int percent) => (int)Math.Round(percent / 100.0 * m.BrightnessMax);

    /// <summary>Notes each monitor's brightness in settings.json first, so it's put back even if the app is closed midway.</summary>
    async Task<bool> SaveOriginals()
    {
        foreach (var m in Tested)
        {
            var (ok, now, max) = await Task.Run(() => (m.TryGet(Monitor.Brightness, out var b, out var x), b, x));
            if (!ok || max <= 0) continue;
            m.BrightnessMax = max;
            _settings.For(m).TestBrightness ??= now;
            if (m == _target) { Run.OriginalBrightness = _settings.For(m).TestBrightness; Run.BrightnessMax = max; }
        }
        _settings.Save();
        return Run.OriginalBrightness != null;
    }

    /// <summary>Sets every monitor whose own brightness is noted. Returns whether the tested one accepted it.</summary>
    async Task<bool> SetAll(int percent)
    {
        var jobs = Tested.Where(m => _settings.For(m).TestBrightness != null)
            .Select(m => Task.Run(() => (m, ok: m.TrySet(Monitor.Brightness, Scale(m, percent))))).ToList();
        return (await Task.WhenAll(jobs)).Any(r => r.m == _target && r.ok);
    }

    /// <summary>Puts back the brightness a test noted. True when nothing is left to restore.</summary>
    public static bool RestoreAll(AppSettings settings, IEnumerable<Monitor> monitors)
    {
        bool all = true;
        foreach (var m in monitors)
        {
            var s = settings.For(m);
            if (s.TestBrightness is not { } value) continue;
            if (m.TrySet(Monitor.Brightness, value)) { m.BrightnessNow = value; s.TestBrightness = null; }
            else all = false;
        }
        return all;
    }

    async Task<TestSample> Sample(TestPhase phase)
    {
        double at = _clock.Elapsed.TotalSeconds;
        var (b, c) = await Task.Run(() => (Read(Monitor.Brightness), Read(Monitor.Contrast)));
        var s = new TestSample(at, phase, b, c);
        Run.Samples.Add(s);
        if (Run.Marks.Count == 0 || at - Run.Marks[^1].Seconds > 2)
            _live.Text = b is { } v ? $"The monitor says its brightness is {v * 100 / Math.Max(1, Run.BrightnessMax)}%" : "The monitor didn't answer";
        return s;

        int? Read(byte code) => _target.Supports(code) && _target.TryGet(code, out var v, out _) ? v : null;
    }

    /// <summary>Reads every setting the monitor lists. Never writes: makers' own codes aren't documented.</summary>
    static Dictionary<byte, int> ReadAll(Monitor m, CancellationToken ct)
    {
        var all = new Dictionary<byte, int>();
        var codes = m.ListedCodes();
        if (codes.Count == 0) codes = new() { Monitor.Contrast, Monitor.ColorPreset, TestRun.LightSensor, TestRun.PictureMode };
        foreach (var code in codes)
        {
            ct.ThrowIfCancellationRequested();
            if (m.TryGet(code, out var v, out _)) all[code] = v;
        }
        return all;
    }

    void ReadDetails()
    {
        // Usage time is 24 bits: the top byte comes back in the low byte of "maximum".
        if (_target.Supports(0xC0) && _target.TryGet(0xC0, out var low, out var high))
        {
            int hours = ((high & 0xFF) << 16) | (low & 0xFFFF);
            if (hours is > 0 and < 200_000) Run.UsageHours = hours;
        }
        if (Run.Before.TryGetValue(0xC9, out var fw)) Run.Firmware = $"{(fw >> 8) & 0xFF}.{fw & 0xFF}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _other?.Dispose(); _stop.Dispose(); }
        base.Dispose(disposing);
    }
}

static class TestDialogs
{
    /// <summary>Choose the length and a monitor to compare with.</summary>
    public static (int seconds, Monitor? compare)? Setup(IWin32Window owner, Monitor target, List<Monitor> others)
    {
        using var f = DialogBase.New($"Test {target.DisplayNumber} · {target.Model}", 440, 328);
        var intro = new Label
        {
            Location = new Point(12, 12), Size = new Size(416, 58),
            Text = "Fills the screen with test pictures, changes the brightness and checks what the monitor reports. " +
                   "Your brightness is put back at the end.",
        };
        var ecoT = new Label { Text = "First, turn these off in the monitor's menu, if it has them:", Location = new Point(12, 76), AutoSize = true, ForeColor = Theme.Yellow };
        var eco = new Label
        {
            Location = new Point(12, 98), Size = new Size(416, 84), ForeColor = Theme.Muted,
            Text = "•  ECO or power saving (often one of the picture modes)\n•  DCR, dynamic contrast or adaptive contrast\n" +
                   "•  Auto brightness or a light sensor\nButtons don't respond? Try Menu… on its card here first.",
        };
        ComboBox Pick(int y) => new()
        {
            Location = new Point(150, y), Width = 278, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Panel, ForeColor = Theme.Text,
        };
        var timeL = new Label { Text = "Watch for", Location = new Point(12, 195), AutoSize = true };
        var time = Pick(191);
        int[] seconds = { 60, 180, 600 };
        time.Items.AddRange(new object[] { "1 minute", "3 minutes", "10 minutes (comes and goes)" });
        time.SelectedIndex = 1;
        var compareL = new Label { Text = "Compare with", Location = new Point(12, 231), AutoSize = true };
        var compare = Pick(227);
        compare.Items.Add("No other monitor");
        foreach (var m in others) compare.Items.Add($"{m.DisplayNumber} · {m.Model} · {m.PortShort}");
        // The same model makes the fairest comparison.
        int same = others.FindIndex(m => m.Model == target.Model);
        compare.SelectedIndex = others.Count == 0 ? 0 : Math.Max(0, same) + 1;
        var ok = DialogBase.Button("Start", DialogResult.OK, 252, 284);
        var cancel = DialogBase.Button("Cancel", DialogResult.Cancel, 344, 284);
        f.Controls.AddRange(new Control[] { intro, ecoT, eco, timeL, time, compareL, compare, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return (seconds[time.SelectedIndex], compare.SelectedIndex > 0 ? others[compare.SelectedIndex - 1] : null);
    }

    /// <summary>Asks what the user saw. Anything marked during the test is already ticked.</summary>
    public static void Ask(IWin32Window owner, TestRun run)
    {
        using var f = DialogBase.New("What did you see?", 400, 264);
        CheckBox Check(string text, int y, bool on) => new() { Text = text, Location = new Point(12, y), AutoSize = true, Checked = on };
        var black = Check("The tested screen was black the whole time", 12, false);
        var darker = Check("The tested screen got darker", 40, run.Marks.Any(m => !m.Flicker));
        var flicker = Check("The tested screen flickered", 68, run.Marks.Any(m => m.Flicker));
        var both = Check("The comparison screen did it too", 96, false);
        both.Visible = run.CompareName != null;
        var menuL = new Label { Text = "When it happened, the monitor's own menu:", Location = new Point(12, 134), AutoSize = true };
        var menu = new ComboBox
        {
            Location = new Point(12, 158), Width = 376, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Panel, ForeColor = Theme.Text,
        };
        menu.Items.AddRange(new object[] { "I didn't check", "Black, faded or flickered too", "Showed normally, bright and steady" });
        menu.SelectedIndex = 0;
        var ok = DialogBase.Button("See result", DialogResult.OK, 288, 220);
        ok.Width = 100;
        f.Controls.AddRange(new Control[] { black, darker, flicker, both, menuL, menu, ok });
        f.AcceptButton = ok;
        f.ShowDialog(owner);
        run.SawBlack = black.Checked;
        run.SawDarker = darker.Checked;
        run.SawFlicker = flicker.Checked;
        run.CompareToo = both.Checked && run.CompareName != null;
        run.Menu = (MenuCheck)menu.SelectedIndex;
    }

    public static void Result(IWin32Window owner, TestRun run)
    {
        string text = run.ToText();
        string? path = null;
        try
        {
            var folder = Path.Combine(AppSettings.Folder, "tests");
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, $"monitor-test-{run.Started:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, text);
        }
        catch { path = null; }

        using var f = DialogBase.New($"Test result: {run.MonitorName}", 600, 520);
        var head = new Label
        {
            Text = run.Conclude().headline, Location = new Point(12, 12), Size = new Size(576, 66),
            Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.AccentLight,
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Location = new Point(12, 84), Size = new Size(576, 366),
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Text = text, TabStop = false,
        };
        var saved = new Label
        {
            Text = path != null ? "Saved with your other test reports." : "Couldn't save the report. Copy it instead.",
            Location = new Point(12, 484), AutoSize = true, ForeColor = Theme.Muted,
        };
        var open = DialogBase.Button("Open folder", DialogResult.None, 304, 478);
        open.Width = 100;
        open.Enabled = path != null;
        open.Click += (_, _) => { try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } };
        var copy = DialogBase.Button("Copy", DialogResult.None, 412, 478);
        copy.Click += (_, _) => { try { Clipboard.SetText(text); copy.Text = "Copied"; } catch { copy.Text = "Try again"; } };
        var close = DialogBase.Button("Close", DialogResult.OK, 504, 478);
        f.Controls.AddRange(new Control[] { head, box, saved, open, copy, close });
        f.AcceptButton = f.CancelButton = close;
        f.ActiveControl = close;
        f.ShowDialog(owner);
    }
}
