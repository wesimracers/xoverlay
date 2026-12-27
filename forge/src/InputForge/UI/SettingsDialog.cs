using InputForge.Core;

namespace InputForge.UI;

internal sealed class SettingsDialog : Form
{
    private readonly AppHost _host;
    private readonly TextBox _hotkey = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _startWithWindows = new() { Text = "Start with Windows (in the tray)", AutoSize = true };
    private readonly CheckBox _startMinimized = new() { Text = "Start minimized to the tray", AutoSize = true };
    private readonly CheckBox _notifications = new() { Text = "Show notifications (profile switch, errors)", AutoSize = true };
    private readonly NumericUpDown _poll = new() { Minimum = 1, Maximum = 50, Width = 70 };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick };

    public SettingsDialog(AppHost host)
    {
        _host = host;
        Text = "Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var t = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var record = new Button { Text = "Record…", AutoSize = true };
        record.Click += (_, _) =>
        {
            using var dlg = new CaptureDialog(_host, CaptureDialog.Mode.RecordCombo);
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.RecordedCombo is { } c) _hotkey.Text = c;
        };
        Row(t, "On/off hotkey:", _hotkey, record);
        Row(t, "", new Label { Text = "Turns all mappings on/off from anywhere. Leave empty for none.", AutoSize = true, ForeColor = SystemColors.GrayText }, null);
        Row(t, "Controller poll (ms):", _poll, null);
        Row(t, "", new Label { Text = "How often the wheel/controllers are read. 4 ms is a good default.", AutoSize = true, ForeColor = SystemColors.GrayText }, null);
        Row(t, "", _startWithWindows, null);
        Row(t, "", _startMinimized, null);
        Row(t, "", _notifications, null);
        Row(t, "", _error, null);

        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(90, 0) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(90, 0), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Accept();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons, 0, t.RowCount);
        t.SetColumnSpan(buttons, 3);
        Controls.Add(t);
        CancelButton = cancel;

        var c = host.Config;
        _hotkey.Text = c.ToggleHotkey;
        _poll.Value = Math.Clamp(c.JoystickPollMs, 1, 50);
        _startWithWindows.Checked = AppHost.StartWithWindows;
        _startMinimized.Checked = c.StartMinimized;
        _notifications.Checked = c.ShowNotifications;
    }

    private static void Row(TableLayoutPanel t, string label, Control main, Control? extra)
    {
        int row = t.RowCount++;
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 6, 3) }, 0, row);
        t.Controls.Add(main, 1, row);
        if (extra is not null) t.Controls.Add(extra, 2, row);
    }

    private void Accept()
    {
        var hk = _hotkey.Text.Trim();
        if (hk.Length > 0)
        {
            if (!KeyNames.TryParseCombo(hk, out var keys, out var err))
            {
                _error.Text = err;
                return;
            }
            if (keys.Count(k => !KeyNames.IsModifier(k)) != 1 || !keys.Any(KeyNames.IsModifier))
            {
                _error.Text = "Use one or more modifiers plus one key, e.g. Ctrl+Alt+F12.";
                return;
            }
        }
        var c = _host.Config;
        c.ToggleHotkey = hk;
        c.JoystickPollMs = (int)_poll.Value;
        c.StartMinimized = _startMinimized.Checked;
        c.ShowNotifications = _notifications.Checked;
        if (AppHost.StartWithWindows != _startWithWindows.Checked) AppHost.StartWithWindows = _startWithWindows.Checked;
        DialogResult = DialogResult.OK;
    }
}
