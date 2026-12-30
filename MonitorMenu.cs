// Z32 KVM by soybean_alien
namespace Z32KVM;

/// <summary>The monitor's menu on the PC, for monitors whose buttons are hard to use. Built from what the monitor lists.</summary>
sealed class MonitorMenuForm : Form
{
    readonly Monitor _m;
    readonly AppSettings _settings;
    readonly Panel _list = new() { AutoScroll = true, BackColor = Theme.Card };
    readonly Label _status = new() { ForeColor = Theme.Muted, AutoEllipsis = true };
    readonly Dictionary<byte, Action<int, int>> _show = new();   // code -> puts (value, maximum) on screen
    bool _loading, _reading, _again;

    int D(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

    public MonitorMenuForm(Monitor m, AppSettings settings)
    {
        _m = m;
        _settings = settings;
        AutoScaleMode = AutoScaleMode.None;                      // laid out with D() instead
        Text = $"Menu for {m.DisplayNumber} · {m.Model}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Controls.Add(_list);
        Controls.Add(_status);
        Build();
        Shown += (_, _) => ReadAll();
    }

    void Build()
    {
        int w = D(480), y = D(8);
        var codes = _m.ListedCodes();
        bool listed = codes.Count > 0;
        // No list came back this time: offer the settings nearly every monitor has.
        if (!listed) codes = new() { Monitor.Brightness, Monitor.Contrast, Monitor.InputSelect };
        var items = MenuCatalog.Build(codes,
            code => code == Monitor.InputSelect ? _m.Inputs.Where(i => !_settings.For(_m).HiddenInputs.Contains(i)).ToList() : _m.ValuesFor(code),
            (code, v) => code == Monitor.InputSelect ? _settings.InputName(_m, v) : code == Monitor.ColorPreset ? Features.PresetName((byte)v) : null);

        string note = "These are the settings this monitor lets the PC control. If ECO or DCR isn't here, only the monitor's own buttons can change it.";
        if (!listed) note = "The monitor didn't send its list of settings, so only the basics are shown. Close this and click Refresh to try again.";
        if (_settings.NightMode) note += " Night mode is on: turning it off puts your earlier colours back.";
        var intro = new Label { Text = note, ForeColor = Theme.Muted, Location = new Point(D(12), y), MaximumSize = new Size(w - D(24), 0), AutoSize = true };
        _list.Controls.Add(intro);
        y += intro.GetPreferredSize(new Size(w - D(24), 0)).Height + D(8);

        string group = "";
        foreach (var item in items)
        {
            if (item.Group != group)
            {
                group = item.Group;
                _list.Controls.Add(new Label
                {
                    Text = group, AutoSize = true, Location = new Point(D(12), y + D(4)), ForeColor = Theme.AccentLight, Font = new Font("Segoe UI Semibold", 10.5f),
                });
                y += D(32);
            }
            AddRow(item, y, w);
            y += D(34);
        }
        int listH = Math.Min(y + D(8), Math.Min(D(620), System.Windows.Forms.Screen.FromPoint(Cursor.Position).WorkingArea.Height - D(120)));
        _list.SetBounds(0, 0, w + SystemInformation.VerticalScrollBarWidth, listH);
        _status.SetBounds(D(12), listH + D(8), w - D(116), D(24));
        var close = new Button
        {
            Text = "Close", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(w - D(84), listH + D(4), D(84), D(30)),
        };
        Controls.Add(close);
        CancelButton = close;
        ActiveControl = close;                                   // never start on a reset button
        ClientSize = new Size(_list.Width, listH + D(42));
    }

    // Scrolling the list mustn't change the setting that was used last.
    static void NoWheel(object? sender, MouseEventArgs e) { if (e is HandledMouseEventArgs h) h.Handled = true; }

    void AddRow(MenuItemInfo item, int y, int w)
    {
        int x = D(190), cw = w - x - D(70);
        if (item.Kind != MenuKind.Action)
            _list.Controls.Add(new Label { Text = item.Name, AutoSize = true, Location = new Point(D(20), y + D(5)) });
        switch (item.Kind)
        {
            case MenuKind.Slider:
            {
                var bar = new TrackBar { AutoSize = false, TickStyle = TickStyle.None, Bounds = new Rectangle(x, y, cw, D(30)), BackColor = Theme.Card, Enabled = false };
                var num = new Label { AutoSize = true, Location = new Point(x + cw + D(8), y + D(5)), ForeColor = Theme.Good };
                bar.ValueChanged += (_, _) => num.Text = bar.Value.ToString();
                MainForm.Debounce(bar, v => Write(item, v));
                _show[item.Code] = (v, max) =>
                {
                    bar.Enabled = v >= 0 && max > 0;
                    if (!bar.Enabled) { num.Text = "n/a"; return; }
                    if (bar.Capture) return;                      // being dragged
                    bar.Maximum = max;
                    bar.Value = Math.Clamp(v, 0, max);
                    num.Text = bar.Value.ToString();
                };
                bar.MouseWheel += NoWheel;
                _list.Controls.Add(bar);
                _list.Controls.Add(num);
                break;
            }
            case MenuKind.Choice:
            {
                var values = item.Options.Select(o => o.value).ToList();
                var box = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Text,
                    Location = new Point(x, y), Width = cw + D(54), Enabled = false,
                };
                foreach (var o in item.Options) box.Items.Add(o.name);
                box.SelectedIndexChanged += (_, _) =>
                {
                    if (_loading || box.SelectedIndex < 0) return;
                    int v = values[box.SelectedIndex];
                    Task.Run(() => Write(item, v));
                };
                _show[item.Code] = (v, _) =>
                {
                    box.Enabled = v >= 0;
                    box.SelectedIndex = v < 0 ? -1 : values.IndexOf(v & 0xFF);
                };
                box.MouseWheel += NoWheel;
                _list.Controls.Add(box);
                break;
            }
            case MenuKind.Action:
            {
                var b = new Button { Text = item.Name + "…", FlatStyle = FlatStyle.Flat, BackColor = Theme.Tile, Bounds = new Rectangle(D(20), y, D(240), D(30)) };
                b.FlatAppearance.BorderColor = Theme.Border;
                b.Click += (_, _) =>
                {
                    if (MessageBox.Show(this, $"{item.Name} on {_m.DisplayNumber} · {_m.Model}? This can't be undone from here.", "Z32 KVM",
                            MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                        Task.Run(() => Write(item, 1));
                };
                _list.Controls.Add(b);
                break;
            }
            default:
            {
                var v = new Label { AutoSize = true, Location = new Point(x + D(6), y + D(5)), ForeColor = Theme.Muted };
                _show[item.Code] = (value, _) => v.Text = value < 0 ? "no answer" : value.ToString();
                _list.Controls.Add(v);
                break;
            }
        }
    }

    /// <summary>Sends one change, then re-reads: a picture mode or reset moves other settings too. Runs off the UI thread.</summary>
    void Write(MenuItemInfo item, int value)
    {
        bool ok = _m.TrySet(item.Code, value);
        string result = $"{item.Name}: the monitor didn't accept that.";
        if (ok && item.Kind == MenuKind.Action) { result = $"{item.Name}: done."; Thread.Sleep(1500); }
        else if (ok)
        {
            Thread.Sleep(200);
            string wanted = item.Options.FirstOrDefault(o => o.value == value).name ?? value.ToString();
            result = !_m.TryGet(item.Code, out var now, out _) ? $"{item.Name}: sent, but the monitor didn't answer back."
                : (item.Kind == MenuKind.Choice ? now & 0xFF : now) == value ? $"{item.Name} set to {wanted}."
                : $"{item.Name}: the monitor kept its old setting. Another mode may be locking it.";
        }
        if (IsHandleCreated && !IsDisposed)
            try { BeginInvoke(() => { _status.Text = result; ReadAll(); }); } catch (InvalidOperationException) { }   // closed meanwhile
    }

    async void ReadAll()
    {
        if (_reading) { _again = true; return; }
        _reading = true;
        if (_status.Text.Length == 0) _status.Text = "Reading the monitor's settings...";
        do
        {
            _again = false;
            foreach (var (code, show) in _show.ToList())
            {
                var (v, max) = await Task.Run(() => _m.TryGet(code, out var cur, out var top) ? (cur, top) : (-1, 0));
                if (IsDisposed) return;
                if (_again) break;                               // something changed: start over with fresh values
                _loading = true;
                show(v, max);
                _loading = false;
                // Keep the main window's card in step.
                if (v < 0) continue;
                if (code == Monitor.Brightness) { _m.BrightnessNow = v; _m.BrightnessMax = Math.Max(1, max); }
                else if (code == Monitor.Contrast) { _m.ContrastNow = v; _m.ContrastMax = Math.Max(1, max); }
                else if (code == Monitor.ColorPreset) _m.PresetNow = v & 0xFF;
                else if (code == Monitor.InputSelect) _m.CurrentInput = v & 0xFF;
            }
        } while (_again);
        _reading = false;
        if (_status.Text.StartsWith("Reading")) _status.Text = "";
    }
}
