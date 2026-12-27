using System.Diagnostics;
using InputForge.Core;
using InputForge.Platform;

namespace InputForge.UI;

internal sealed class MainForm : Form
{
    private static readonly string[] LayerShort = { "Base", "Shift 1", "Shift 2", "Shift 3" };
    private static readonly Color HighlightColor = Color.FromArgb(255, 241, 168);

    private readonly AppHost _host;
    private bool _allowVisible;
    private bool _exiting;
    private bool _trayHintShown;
    private bool _updatingUi;
    private volatile bool _monitorActive;

    private readonly ComboBox _profiles = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly CheckBox _enabled = new() { AutoSize = true, Checked = true };
    private readonly ToolStripStatusLabel _layer = new();
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 2000 };
    private readonly DataGridView _grid = new();
    private readonly ToolStripStatusLabel _statusDevices = new() { Spring = false };
    private readonly ToolStripStatusLabel _statusInput = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _statusWarn = new() { ForeColor = Color.DarkOrange, IsLink = true };
    private readonly NotifyIcon _tray = new();
    private readonly ToolStripMenuItem _trayEnabled = new("Mappings enabled");
    private readonly ToolStripMenuItem _trayProfiles = new("Profile");
    private readonly Icon _iconOn = AppIcon.Create(true);
    private readonly Icon _iconOff = AppIcon.Create(false);
    private readonly System.Windows.Forms.Timer _tapTimer = new() { Interval = 250 };
    private readonly List<DataGridViewRow> _tapRows = new();

    public MainForm(AppHost host, bool startHidden)
    {
        _host = host;
        _allowVisible = !startHidden;
        Text = "InputForge" + (AppHost.IsAdministrator ? " (Administrator)" : "");
        Icon = _iconOn;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(940, 560);
        MinimumSize = new Size(720, 400);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        BuildTray();

        _host.InputSeen += e => { if (_monitorActive) Ui(() => OnInputSeen(e)); };
        _host.StateChanged += c => Ui(() => OnStateChanged(c));
        _host.ErrorRaised += msg => Ui(() => Notify("InputForge", msg, ToolTipIcon.Error, force: true));
        _host.DevicesChanged += () => Ui(RefreshStatus);
        _tapTimer.Tick += (_, _) => ClearTapHighlights();
        _statusTimer.Tick += (_, _) => { if (Visible) RefreshStatus(); };
        _statusTimer.Start();
        VisibleChanged += (_, _) => _monitorActive = Visible;

        RefreshAll();
    }

    // ---------------------------------------------------------------- layout

    private void BuildLayout()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("&Settings…", null, (_, _) => OpenSettings());
        file.DropDownItems.Add("Open &config folder", null, (_, _) => OpenPath(_host.Store.Directory));
        file.DropDownItems.Add("Open &log file", null, (_, _) => { if (Log.FilePath is { } p && File.Exists(p)) OpenPath(p); });
        file.DropDownItems.Add("&Reload config from disk", null, (_, _) => ReloadFromDisk());
        file.DropDownItems.Add(new ToolStripSeparator());
        if (!AppHost.IsAdministrator)
            file.DropDownItems.Add("Restart as &administrator", null, (_, _) => RestartAsAdmin());
        file.DropDownItems.Add("E&xit", null, (_, _) => ExitApp());
        var ctrl = new ToolStripMenuItem("&Controllers");
        ctrl.DropDownItems.Add("&Refresh controllers", null, (_, _) => _host.RescanControllers());
        ctrl.DropDownItems.Add("&Show connected controllers", null, (_, _) => ShowControllers());
        ctrl.DropDownItems.Add("Windows &game controller settings", null, (_, _) => OpenPath("joy.cpl"));
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("&How to use", null, (_, _) => ShowHelp());
        help.DropDownItems.Add("&About", null, (_, _) => MessageBox.Show(this,
            $"InputForge {Application.ProductVersion}\nMap keyboard keys, mouse buttons and wheel/controller buttons to keys, combos, apps and more.\n\nConfig: {_host.Store.FilePath}",
            "About InputForge", MessageBoxButtons.OK, MessageBoxIcon.Information));
        menu.Items.AddRange(new ToolStripItem[] { file, ctrl, help });

        // Profile bar
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4), WrapContents = false };
        top.Controls.Add(new Label { Text = "Profile:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(_profiles);
        top.Controls.Add(SmallButton("New", NewProfile));
        top.Controls.Add(SmallButton("Duplicate", DuplicateProfile));
        top.Controls.Add(SmallButton("Rename", RenameProfile));
        top.Controls.Add(SmallButton("Delete", DeleteProfile));
        var spacer = new Label { Width = 24 };
        top.Controls.Add(spacer);
        _enabled.Padding = new Padding(0, 4, 0, 0);
        top.Controls.Add(_enabled);
        _profiles.SelectedIndexChanged += (_, _) => OnProfileSelected();
        _enabled.CheckedChanged += (_, _) => { if (!_updatingUi) _host.SetEnabled(_enabled.Checked); };

        // Grid
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = true;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.RowHeadersVisible = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.None;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "On", HeaderText = "On", FillWeight = 6, ToolTipText = "Enabled" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Layer", HeaderText = "Layer", FillWeight = 9 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Input", HeaderText = "When I press", FillWeight = 30 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Do this", FillWeight = 30 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Block", HeaderText = "Block", FillWeight = 7 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "Note", FillWeight = 25 });
        _grid.CellContentClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) ToggleEnabled(e.RowIndex); };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex != 0) EditMapping(); };
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { DeleteMapping(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { EditMapping(); e.Handled = true; }
        };

        // Bottom buttons
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
        bottom.Controls.Add(SmallButton("Add mapping…", AddMapping, bold: true));
        bottom.Controls.Add(SmallButton("Edit…", EditMapping));
        bottom.Controls.Add(SmallButton("Duplicate", DuplicateMapping));
        bottom.Controls.Add(SmallButton("Delete", DeleteMapping));
        bottom.Controls.Add(SmallButton("Move up", () => MoveMapping(-1)));
        bottom.Controls.Add(SmallButton("Move down", () => MoveMapping(+1)));

        var status = new StatusStrip();
        status.Items.AddRange(new ToolStripItem[] { _layer, new ToolStripSeparator(), _statusDevices, new ToolStripSeparator(), _statusInput, _statusWarn });
        _statusWarn.Click += (_, _) => ShowWarnings();

        Controls.Add(_grid);
        Controls.Add(top);
        Controls.Add(bottom);
        Controls.Add(status);
        Controls.Add(menu);
        MainMenuStrip = menu;
    }

    private static Button SmallButton(string text, Action onClick, bool bold = false)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(3) };
        if (bold) b.Font = new Font(b.Font, FontStyle.Bold);
        b.Click += (_, _) => onClick();
        return b;
    }

    private void BuildTray()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open InputForge", null, (_, _) => ShowMain()) { Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) };
        _trayEnabled.Click += (_, _) => _host.SetEnabled(!_host.Engine.Enabled);
        menu.Items.Add(open);
        menu.Items.Add(_trayEnabled);
        menu.Items.Add(_trayProfiles);
        menu.Items.Add("Refresh controllers", null, (_, _) => _host.RescanControllers());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.Icon = _iconOn;
        _tray.Text = "InputForge";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowMain();
    }

    // ---------------------------------------------------------------- visibility / lifetime

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowVisible)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    /// <summary>Called once the input pipeline is running.</summary>
    public void OnHostStarted()
    {
        RefreshStatus();
        RefreshState();
    }

    public void ShowMain()
    {
        _allowVisible = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        RefreshStatus();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                Notify("InputForge is still running", "Mappings stay active. Use the tray icon to open or exit.", ToolTipIcon.Info, force: true);
            }
            return;
        }
        _tray.Visible = false;
        base.OnFormClosing(e);
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray.Visible = false;
        Close();
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _tapTimer.Dispose();
            _statusTimer.Dispose();
            _iconOn.Dispose();
            _iconOff.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Ui(Action a)
    {
        try
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(a);
        }
        catch (InvalidOperationException)
        {
            // Form is closing.
        }
    }

    private void Notify(string title, string text, ToolTipIcon icon, bool force = false)
    {
        if (!force && !_host.Config.ShowNotifications) return;
        try { _tray.ShowBalloonTip(2000, title, text, icon); } catch { /* ignore */ }
    }

    // ---------------------------------------------------------------- refresh

    private Profile ActiveProfile => _host.Config.Active ?? _host.Config.Profiles[0];

    private void RefreshAll()
    {
        RefreshProfiles();
        RefreshGrid();
        RefreshState();
        RefreshStatus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_host.StartupWarning is { } w && !_startupWarningShown)
        {
            _startupWarningShown = true;
            BeginInvoke(() => MessageBox.Show(w, "InputForge", MessageBoxButtons.OK, MessageBoxIcon.Warning));
        }
    }

    private bool _startupWarningShown;

    private void RefreshProfiles()
    {
        _updatingUi = true;
        _profiles.Items.Clear();
        foreach (var p in _host.Config.Profiles) _profiles.Items.Add(p.Name);
        _profiles.SelectedItem = ActiveProfile.Name;
        _updatingUi = false;

        _trayProfiles.DropDownItems.Clear();
        foreach (var p in _host.Config.Profiles)
        {
            var name = p.Name;
            var item = new ToolStripMenuItem(name) { Checked = ReferenceEquals(p, ActiveProfile) };
            item.Click += (_, _) => SelectProfile(name);
            _trayProfiles.DropDownItems.Add(item);
        }
    }

    private void RefreshGrid(int selectIndex = -1)
    {
        int keep = selectIndex >= 0 ? selectIndex : (_grid.CurrentRow?.Index ?? 0);
        _grid.Rows.Clear();
        foreach (var m in ActiveProfile.Mappings)
        {
            bool valid = MappingValidator.Validate(m, _host.Config) is null;
            InputId.TryParse(m.Input, out var id);
            int idx = _grid.Rows.Add(m.Enabled, LayerShort[Math.Clamp(m.Layer, 0, 3)], m.Input, m.Action.Describe(),
                m.Block && id.CanSuppress ? "Yes" : "—", (valid ? "" : "[!] ") + (m.Note ?? ""));
            var row = _grid.Rows[idx];
            row.Tag = m;
            if (!m.Enabled) row.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            if (!valid) row.DefaultCellStyle.ForeColor = Color.Firebrick;
        }
        if (_grid.Rows.Count > 0)
        {
            keep = Math.Clamp(keep, 0, _grid.Rows.Count - 1);
            _grid.CurrentCell = _grid.Rows[keep].Cells[2];
        }
    }

    private void RefreshState()
    {
        bool on = _host.Engine.Enabled;
        _updatingUi = true;
        var hk = _host.Config.ToggleHotkey;
        _enabled.Text = "Mappings enabled" + (string.IsNullOrWhiteSpace(hk) ? "" : $"  ({hk})");
        _enabled.Checked = on;
        _updatingUi = false;
        _trayEnabled.Checked = on;
        _tray.Icon = on ? _iconOn : _iconOff;
        Icon = on ? _iconOn : _iconOff;
        var tip = $"InputForge - {(on ? ActiveProfile.Name : "paused")}";
        _tray.Text = tip.Length > 63 ? tip[..62] + "…" : tip; // Windows tooltip limit
        int layer = _host.Engine.CurrentLayer;
        _layer.Text = "Layer: " + LayerShort[Math.Clamp(layer, 0, 3)];
        _layer.ForeColor = layer == 0 ? SystemColors.ControlText : Color.DarkOrange;
    }

    private void RefreshStatus()
    {
        var names = _host.ControllerNames;
        _statusDevices.Text = names.Count == 0 ? "Controllers: none found" : "Controllers: " + string.Join(", ", names);
        if (!_host.HooksRunning) _statusDevices.Text += "  |  [!] keyboard/mouse hooks not active";
        var warnings = _host.Engine.Warnings;
        _statusWarn.Text = warnings.Count == 0 ? "" : $"[!] {warnings.Count} mapping problem(s) - click for details";
        _statusWarn.ToolTipText = string.Join("\n", warnings);
    }

    // ---------------------------------------------------------------- engine/state events

    private void OnInputSeen(InputEvent e)
    {
        _statusInput.Text = $"Last input: {e.Input}  {(e.Phase == InputPhase.Up ? "released" : "pressed")}";
        var key = e.Input.LookupKey();
        var anyKey = e.Input.WithAnyDevice().LookupKey();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is not Mapping m || !InputId.TryParse(m.Input, out var id)) continue;
            var rk = id.LookupKey();
            if (rk != key && rk != anyKey) continue;
            switch (e.Phase)
            {
                case InputPhase.Down:
                    row.DefaultCellStyle.BackColor = HighlightColor;
                    break;
                case InputPhase.Up:
                    row.DefaultCellStyle.BackColor = Color.Empty;
                    break;
                case InputPhase.Tap:
                    row.DefaultCellStyle.BackColor = HighlightColor;
                    _tapRows.Add(row);
                    _tapTimer.Stop();
                    _tapTimer.Start();
                    break;
            }
        }
    }

    private void ClearTapHighlights()
    {
        _tapTimer.Stop();
        foreach (var r in _tapRows)
            if (r.DataGridView is not null) r.DefaultCellStyle.BackColor = Color.Empty;
        _tapRows.Clear();
    }

    private void OnStateChanged(OutputCommand c)
    {
        switch (c)
        {
            case ProfileChangedOutput p:
                _host.Config.ActiveProfile = p.Profile;
                _host.Apply(out _);
                RefreshProfiles();
                RefreshGrid(0);
                Notify("Profile", p.Profile, ToolTipIcon.Info);
                break;
            case EnabledChangedOutput en:
                Notify("InputForge", en.Enabled ? "Mappings enabled" : "Mappings paused", ToolTipIcon.Info);
                break;
        }
        RefreshState();
    }

    // ---------------------------------------------------------------- commit helper

    private void Commit(int selectIndex = -1)
    {
        if (!_host.Apply(out var err))
            MessageBox.Show(this, $"The change is active but could not be saved:\n{err}", "InputForge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        RefreshGrid(selectIndex);
        RefreshState();
        RefreshStatus();
    }

    // ---------------------------------------------------------------- profiles

    private void OnProfileSelected()
    {
        if (_updatingUi || _profiles.SelectedItem is not string name) return;
        SelectProfile(name);
    }

    private void SelectProfile(string name)
    {
        if (string.Equals(name, _host.Config.ActiveProfile, StringComparison.OrdinalIgnoreCase)) return;
        _host.Config.ActiveProfile = name;
        Commit(0);
        RefreshProfiles();
    }

    private bool NameTaken(string name, Profile? except = null) =>
        _host.Config.Profiles.Any(p => !ReferenceEquals(p, except) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private string? AskProfileName(string title, string initial, Profile? except = null)
    {
        while (true)
        {
            var name = Prompt.Ask(this, title, "Profile name:", initial);
            if (name is null) return null;
            if (name.Length == 0 || name is ActionSpec.NextProfile or ActionSpec.PreviousProfile)
                MessageBox.Show(this, "Please enter a valid name.", title);
            else if (NameTaken(name, except))
                MessageBox.Show(this, $"A profile named '{name}' already exists.", title);
            else return name;
            initial = name;
        }
    }

    private void NewProfile()
    {
        var name = AskProfileName("New profile", "New profile");
        if (name is null) return;
        _host.Config.Profiles.Add(new Profile { Name = name });
        _host.Config.ActiveProfile = name;
        Commit(0);
        RefreshProfiles();
    }

    private void DuplicateProfile()
    {
        var src = ActiveProfile;
        var name = AskProfileName("Duplicate profile", src.Name + " copy");
        if (name is null) return;
        var copy = src.Clone();
        copy.Name = name;
        _host.Config.Profiles.Add(copy);
        _host.Config.ActiveProfile = name;
        Commit(0);
        RefreshProfiles();
    }

    private void RenameProfile()
    {
        var p = ActiveProfile;
        var old = p.Name;
        var name = AskProfileName("Rename profile", old, p);
        if (name is null || name == old) return;
        p.Name = name;
        foreach (var m in _host.Config.Profiles.SelectMany(x => x.Mappings))
            if (m.Action.Type == ActionType.SwitchProfile && string.Equals(m.Action.Profile, old, StringComparison.OrdinalIgnoreCase))
                m.Action.Profile = name;
        _host.Config.ActiveProfile = name;
        Commit();
        RefreshProfiles();
    }

    private void DeleteProfile()
    {
        if (_host.Config.Profiles.Count <= 1)
        {
            MessageBox.Show(this, "You need at least one profile.", "Delete profile");
            return;
        }
        var p = ActiveProfile;
        if (MessageBox.Show(this, $"Delete profile '{p.Name}' and its {p.Mappings.Count} mapping(s)?", "Delete profile",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _host.Config.Profiles.Remove(p);
        _host.Config.ActiveProfile = _host.Config.Profiles[0].Name;
        Commit(0);
        RefreshProfiles();
    }

    // ---------------------------------------------------------------- mappings

    private int SelectedIndex => _grid.CurrentRow?.Index ?? -1;

    private void AddMapping()
    {
        using var dlg = new MappingDialog(_host, ActiveProfile, null);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;
        ActiveProfile.Mappings.Add(dlg.Result);
        Commit(ActiveProfile.Mappings.Count - 1);
    }

    private void EditMapping()
    {
        int i = SelectedIndex;
        if (i < 0 || i >= ActiveProfile.Mappings.Count) return;
        var original = ActiveProfile.Mappings[i];
        using var dlg = new MappingDialog(_host, ActiveProfile, original);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;
        ActiveProfile.Mappings[i] = dlg.Result;
        Commit(i);
    }

    private void DuplicateMapping()
    {
        int i = SelectedIndex;
        if (i < 0 || i >= ActiveProfile.Mappings.Count) return;
        var copy = ActiveProfile.Mappings[i].Clone();
        copy.Enabled = false; // avoid an immediate duplicate-input conflict
        copy.Note = (copy.Note ?? "") + " (copy)";
        ActiveProfile.Mappings.Insert(i + 1, copy);
        Commit(i + 1);
    }

    private void DeleteMapping()
    {
        int i = SelectedIndex;
        if (i < 0 || i >= ActiveProfile.Mappings.Count) return;
        var m = ActiveProfile.Mappings[i];
        if (MessageBox.Show(this, $"Delete mapping {m.Input} → {m.Action.Describe()}?", "Delete mapping",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        ActiveProfile.Mappings.RemoveAt(i);
        Commit(Math.Max(0, i - 1));
    }

    private void MoveMapping(int delta)
    {
        int i = SelectedIndex, j = i + delta;
        var list = ActiveProfile.Mappings;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
        Commit(j);
    }

    private void ToggleEnabled(int rowIndex)
    {
        if (rowIndex >= ActiveProfile.Mappings.Count) return;
        var m = ActiveProfile.Mappings[rowIndex];
        if (!m.Enabled)
        {
            // Enabling: refuse if another enabled mapping already uses this input on the same layer.
            InputId.TryParse(m.Input, out var id);
            var clash = ActiveProfile.Mappings.FirstOrDefault(o => !ReferenceEquals(o, m) && o.Enabled && o.Layer == m.Layer
                && InputId.TryParse(o.Input, out var oid) && oid.LookupKey() == id.LookupKey());
            if (clash is not null)
            {
                MessageBox.Show(this, $"{m.Input} is already mapped on this layer ({clash.Action.Describe()}). Disable that one first.", "InputForge");
                return;
            }
            var err = MappingValidator.Validate(m, _host.Config);
            if (err is not null)
            {
                MessageBox.Show(this, $"This mapping can't be enabled yet: {err}\n\nUse Edit… to fix it.", "InputForge");
                return;
            }
        }
        m.Enabled = !m.Enabled;
        Commit(rowIndex);
    }

    // ---------------------------------------------------------------- misc

    private void OpenSettings()
    {
        using var dlg = new SettingsDialog(_host);
        if (dlg.ShowDialog(this) == DialogResult.OK) Commit();
    }

    private void ReloadFromDisk()
    {
        var r = _host.Store.Load();
        if (r.Warning is not null) MessageBox.Show(this, r.Warning, "InputForge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _host.ReplaceConfig(r.Config);
        Commit(0);
        RefreshProfiles();
    }

    private void ShowControllers()
    {
        var names = _host.ControllerNames;
        MessageBox.Show(this,
            names.Count == 0
                ? "No game controllers found.\n\nMake sure the wheel base / hub is connected and powered, then use Controllers > Refresh."
                : "Connected controllers:\n\n• " + string.Join("\n• ", names) + "\n\nPress a button on the wheel: the status bar shows its name and number.",
            "Controllers", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowWarnings()
    {
        var w = _host.Engine.Warnings;
        if (w.Count > 0) MessageBox.Show(this, string.Join("\n\n", w), "Mapping problems (these mappings are ignored)", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ShowHelp()
    {
        MessageBox.Show(this,
            "1. Click 'Add mapping…'.\n" +
            "2. Click 'Detect…' and press the key, mouse button or wheel button you want to use.\n" +
            "3. Pick what it should do: a key or combo (Enter, Esc, A, Ctrl+Shift+Esc, Win+Tab, MediaNext…), type text, open an app/URL, a mouse click, a shift layer or a profile switch. 'Quick pick' has ready-made actions.\n" +
            "4. OK. It works immediately and is saved automatically.\n\n" +
            "Shift layers: map a button to 'Shift layer (hold)'. While you hold it, other inputs use their mappings on that layer (set 'Layer' in the mapping); inputs without one keep their Base action.\n\n" +
            "Block: keyboard keys and mouse buttons can be hidden from other apps. Wheel/controller buttons cannot be hidden from games; unbind them in the game if needed.\n\n" +
            $"Pause everything: {(_host.Config.ToggleHotkey.Length > 0 ? _host.Config.ToggleHotkey : "tray menu")} or the tray icon.\n\n" +
            "If a game or app runs as administrator, run InputForge as administrator too (File menu), otherwise Windows blocks the keys it sends.",
            "How to use InputForge", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", Arguments = "--restarted" })?.Dispose();
            ExitApp();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // User cancelled the UAC prompt.
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "InputForge");
        }
    }
}
