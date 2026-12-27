using InputForge.Core;

namespace InputForge.UI;

/// <summary>Create or edit one mapping: input -> action.</summary>
internal sealed class MappingDialog : Form
{
    private sealed record TypeItem(ActionType Type, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly TypeItem[] TypeItems =
    {
        new(ActionType.SendKeys, "Press key / key combo"),
        new(ActionType.TypeText, "Type text"),
        new(ActionType.Launch, "Open app / file / folder / URL"),
        new(ActionType.MouseButton, "Mouse click / scroll"),
        new(ActionType.ShiftHold, "Shift layer (hold)"),
        new(ActionType.ShiftToggle, "Shift layer (toggle on/off)"),
        new(ActionType.SwitchProfile, "Switch profile"),
        new(ActionType.None, "Do nothing (just block the input)"),
    };

    private static readonly string[] LayerNames = { "Base", "Shift layer 1", "Shift layer 2", "Shift layer 3" };

    private readonly AppHost _host;
    private readonly Profile _profile;
    private readonly Mapping? _original;

    private readonly TextBox _input = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _anyDevice = new() { Text = "Match this button on any controller", AutoSize = true };
    private readonly ComboBox _layer = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button _presetButton = new() { Text = "Ready-made actions…", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ContextMenuStrip _presetMenu = new();
    private string? _autoNote;
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };

    private readonly TextBox _keys = new() { Dock = DockStyle.Fill };
    private readonly Button _keyButton = new() { Text = "Insert key…", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ContextMenuStrip _keyMenu = new();
    private readonly TextBox _text = new() { Dock = DockStyle.Fill, Multiline = true, Height = 60, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly TextBox _path = new() { Dock = DockStyle.Fill };
    private readonly TextBox _args = new() { Dock = DockStyle.Fill };
    private readonly TextBox _workDir = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _mouse = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _shiftLayer = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _profileTarget = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };

    private readonly CheckBox _block = new() { Text = "Block the original key / mouse button (other apps won't see it)", AutoSize = true, Checked = true };
    private readonly CheckBox _enabled = new() { Text = "Enabled", AutoSize = true, Checked = true };
    private readonly TextBox _note = new() { Dock = DockStyle.Fill };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(560, 0) };

    private readonly List<Control[]> _rowsKeys = new(), _rowsText = new(), _rowsLaunch = new(), _rowsMouse = new(), _rowsShift = new(), _rowsProfile = new(), _rowsNone = new();

    public Mapping? Result { get; private set; }

    public MappingDialog(AppHost host, Profile profile, Mapping? existing)
    {
        _host = host;
        _profile = profile;
        _original = existing;
        Text = existing is null ? "Add mapping" : "Edit mapping";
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
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 400));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // --- Input
        var detect = new Button { Text = "Detect…", AutoSize = true };
        detect.Click += (_, _) => DetectInput();
        AddRow(t, "When I press:", _input, detect);
        AddRow(t, "", _anyDevice, null);
        AddRow(t, "", Hint("Click Detect, then press a key, mouse button or wheel button. Examples: Key:F13, Mouse:X1, Joy:Simucube 2 Sport:Button 5"), null);
        _input.TextChanged += (_, _) => UpdateInputState();
        _anyDevice.CheckedChanged += (_, _) => ToggleAnyDevice();

        _layer.Items.AddRange(LayerNames);
        AddRow(t, "Layer:", _layer, null);
        AddRow(t, "", Hint("Base = normal. Shift layer N = only while a 'Shift layer' input is held/toggled. Unmapped inputs on a shift layer use their Base mapping."), null);

        AddRow(t, "", Separator(), null);

        // --- Action
        foreach (var p in Presets.All)
        {
            var preset = p;
            _presetMenu.Items.Add(preset.Name, null, (_, _) => ApplyPreset(preset));
        }
        _presetButton.Click += (_, _) => _presetMenu.Show(_presetButton, new Point(0, _presetButton.Height));
        AddRow(t, "Quick pick:", _presetButton, null);

        _type.Items.AddRange(TypeItems);
        _type.SelectedIndexChanged += (_, _) => UpdateActionRows();
        AddRow(t, "Do this:", _type, null);

        var record = new Button { Text = "Record…", AutoSize = true };
        record.Click += (_, _) => RecordCombo();
        _rowsKeys.Add(AddRow(t, "Keys:", _keys, record));
        foreach (var (group, keys) in KeyNames.PickerGroups)
        {
            var sub = new ToolStripMenuItem(group);
            foreach (var k in keys)
            {
                var key = k;
                sub.DropDownItems.Add(key, null, (_, _) => InsertKey(key));
            }
            _keyMenu.Items.Add(sub);
        }
        _keyButton.Click += (_, _) => _keyMenu.Show(_keyButton, new Point(0, _keyButton.Height));
        _rowsKeys.Add(AddRow(t, "", _keyButton, null));
        _rowsKeys.Add(AddRow(t, "", Hint("Single key or combo joined with +, e.g. Enter, A, 7, Ctrl+Shift+Esc, Win+Tab, MediaNext, VolumeUp. Held as long as you hold the input."), null));

        _rowsText.Add(AddRow(t, "Text:", _text, null));

        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) => BrowsePath();
        _rowsLaunch.Add(AddRow(t, "Program / URL:", _path, browse));
        _rowsLaunch.Add(AddRow(t, "Arguments:", _args, null));
        _rowsLaunch.Add(AddRow(t, "Start in:", _workDir, null));
        _rowsLaunch.Add(AddRow(t, "", Hint("Examples: C:\\Program Files\\Spotify\\Spotify.exe · https://example.com · %USERPROFILE%\\Documents · ms-settings:sound · shell:AppsFolder\\<AppID> for Store apps"), null));

        _mouse.Items.AddRange(Enum.GetValues<MouseButton>().Cast<object>().ToArray());
        _rowsMouse.Add(AddRow(t, "Mouse:", _mouse, null));

        for (int i = 1; i <= AppConfig.MaxLayer; i++) _shiftLayer.Items.Add(LayerNames[i]);
        _rowsShift.Add(AddRow(t, "Layer:", _shiftLayer, null));
        _rowsShift.Add(AddRow(t, "", Hint("Then add mappings on that layer for the other buttons (set their Layer above)."), null));

        _profileTarget.Items.Add(ActionSpec.NextProfile);
        _profileTarget.Items.Add(ActionSpec.PreviousProfile);
        foreach (var p in host.Config.Profiles) _profileTarget.Items.Add(p.Name);
        _rowsProfile.Add(AddRow(t, "Profile:", _profileTarget, null));

        _rowsNone.Add(AddRow(t, "", Hint("Does nothing. With 'Block' ticked this disables the key/button."), null));

        AddRow(t, "", Separator(), null);
        AddRow(t, "", _block, null);
        AddRow(t, "", _enabled, null);
        AddRow(t, "Note:", _note, null);
        AddRow(t, "", _error, null);

        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(90, 0) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(90, 0), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Accept();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons, 0, t.RowCount);
        t.SetColumnSpan(buttons, 3);
        t.RowCount++;

        Controls.Add(t);
        AcceptButton = null; // Enter in the text box should not close the dialog
        CancelButton = cancel;

        LoadMapping(existing ?? new Mapping { Input = "", Action = new ActionSpec { Type = ActionType.SendKeys } });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _presetMenu.Dispose();
            _keyMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(400, 0), Margin = new Padding(3, 0, 3, 6) };

    private static Label Separator() => new() { AutoSize = false, Height = 2, BorderStyle = BorderStyle.Fixed3D, Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };

    private static Control[] AddRow(TableLayoutPanel t, string label, Control main, Control? extra)
    {
        int row = t.RowCount++;
        var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 6, 3) };
        t.Controls.Add(l, 0, row);
        t.Controls.Add(main, 1, row);
        if (extra is not null) t.Controls.Add(extra, 2, row);
        return extra is null ? new Control[] { l, main } : new[] { l, main, extra };
    }

    private void LoadMapping(Mapping m)
    {
        _input.Text = m.Input;
        _layer.SelectedIndex = Math.Clamp(m.Layer, 0, AppConfig.MaxLayer);
        _block.Checked = m.Block;
        _enabled.Checked = m.Enabled;
        _note.Text = m.Note ?? "";
        LoadAction(m.Action);
        UpdateInputState();
    }

    private void LoadAction(ActionSpec a)
    {
        _type.SelectedItem = TypeItems.First(i => i.Type == a.Type);
        _keys.Text = a.Keys ?? "";
        _text.Text = a.Text ?? "";
        _path.Text = a.Path ?? "";
        _args.Text = a.Arguments ?? "";
        _workDir.Text = a.WorkingDirectory ?? "";
        _mouse.SelectedItem = a.Button ?? MouseButton.Left;
        _shiftLayer.SelectedIndex = Math.Clamp((a.Layer ?? 1) - 1, 0, AppConfig.MaxLayer - 1);
        _profileTarget.SelectedItem = a.Profile is not null && _profileTarget.Items.Contains(a.Profile) ? a.Profile : ActionSpec.NextProfile;
        UpdateActionRows();
    }

    private ActionSpec BuildAction()
    {
        var type = ((TypeItem)_type.SelectedItem!).Type;
        var a = new ActionSpec { Type = type };
        switch (type)
        {
            case ActionType.SendKeys: a.Keys = _keys.Text.Trim(); break;
            case ActionType.TypeText: a.Text = _text.Text.Replace("\r\n", "\n"); break;
            case ActionType.Launch:
                a.Path = _path.Text.Trim();
                a.Arguments = string.IsNullOrWhiteSpace(_args.Text) ? null : _args.Text.Trim();
                a.WorkingDirectory = string.IsNullOrWhiteSpace(_workDir.Text) ? null : _workDir.Text.Trim();
                break;
            case ActionType.MouseButton: a.Button = (MouseButton?)_mouse.SelectedItem; break;
            case ActionType.ShiftHold:
            case ActionType.ShiftToggle: a.Layer = _shiftLayer.SelectedIndex + 1; break;
            case ActionType.SwitchProfile: a.Profile = _profileTarget.SelectedItem as string; break;
        }
        return a;
    }

    private void UpdateActionRows()
    {
        var type = (_type.SelectedItem as TypeItem)?.Type ?? ActionType.SendKeys;
        SuspendLayout();
        void Show(List<Control[]> rows, bool visible)
        {
            foreach (var r in rows) foreach (var c in r) c.Visible = visible;
        }
        Show(_rowsKeys, type == ActionType.SendKeys);
        Show(_rowsText, type == ActionType.TypeText);
        Show(_rowsLaunch, type == ActionType.Launch);
        Show(_rowsMouse, type == ActionType.MouseButton);
        Show(_rowsShift, type is ActionType.ShiftHold or ActionType.ShiftToggle);
        Show(_rowsProfile, type == ActionType.SwitchProfile);
        Show(_rowsNone, type == ActionType.None);
        ResumeLayout(true);
    }

    private void UpdateInputState()
    {
        bool parsed = InputId.TryParse(_input.Text, out var id);
        bool joy = parsed && id.Kind == InputKind.Joystick;
        _anyDevice.Enabled = joy;
        _updatingInput = true;
        _anyDevice.Checked = joy && id.Device == InputId.AnyDevice;
        _updatingInput = false;
        _block.Enabled = !parsed || id.CanSuppress;
        if (parsed && !id.CanSuppress) _block.Text = "Block the original (not possible for wheel/controller buttons - games still see them)";
        else _block.Text = "Block the original key / mouse button (other apps won't see it)";
    }

    private string? _lastSpecificDevice;
    private bool _updatingInput;

    private void ToggleAnyDevice()
    {
        if (_updatingInput) return;
        if (!InputId.TryParse(_input.Text, out var id) || id.Kind != InputKind.Joystick) return;
        if (_anyDevice.Checked && id.Device != InputId.AnyDevice)
        {
            _lastSpecificDevice = id.Device;
            _input.Text = id.WithAnyDevice().ToString();
        }
        else if (!_anyDevice.Checked && id.Device == InputId.AnyDevice)
        {
            var dev = _lastSpecificDevice ?? _host.ControllerNames.FirstOrDefault();
            if (dev is not null) _input.Text = (id with { Device = dev }).ToString();
            else _anyDevice.Checked = true;
        }
    }

    private void DetectInput()
    {
        using var dlg = new CaptureDialog(_host, CaptureDialog.Mode.DetectInput);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.DetectedInput is { } id)
        {
            _input.Text = id.ToString();
            if (id.Kind == InputKind.Joystick) _lastSpecificDevice = id.Device;
        }
    }

    private void RecordCombo()
    {
        using var dlg = new CaptureDialog(_host, CaptureDialog.Mode.RecordCombo);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.RecordedCombo is { } combo)
            _keys.Text = combo;
    }

    private void InsertKey(string key)
    {
        var cur = _keys.Text.Trim();
        _keys.Text = cur.Length == 0 || cur.EndsWith('+') ? cur + key : cur + "+" + key;
    }

    private void ApplyPreset(ActionPreset p)
    {
        LoadAction(p.Action.Clone());
        // Fill the note only if the user hasn't written their own.
        if (string.IsNullOrWhiteSpace(_note.Text) || _note.Text == _autoNote)
        {
            _note.Text = p.Name;
            _autoNote = p.Name;
        }
    }

    private void BrowsePath()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Choose a program or file",
            Filter = "Programs and shortcuts (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|All files (*.*)|*.*",
            CheckFileExists = true,
            DereferenceLinks = false,
        };
        if (ofd.ShowDialog(this) == DialogResult.OK) _path.Text = ofd.FileName;
    }

    private void Accept()
    {
        var m = new Mapping
        {
            Input = InputId.TryParse(_input.Text, out var id) ? id.ToString() : _input.Text.Trim(),
            Layer = _layer.SelectedIndex,
            Action = BuildAction(),
            Block = _block.Checked,
            Enabled = _enabled.Checked,
            Note = string.IsNullOrWhiteSpace(_note.Text) ? null : _note.Text.Trim(),
        };

        var err = MappingValidator.Validate(m, _host.Config);
        if (err is null && m.Enabled)
        {
            var dup = _profile.Mappings.FirstOrDefault(o => !ReferenceEquals(o, _original) && o.Enabled && o.Layer == m.Layer
                && InputId.TryParse(o.Input, out var oid) && oid.LookupKey() == id.LookupKey());
            if (dup is not null) err = $"{m.Input} already has an enabled mapping on {LayerNames[m.Layer]} ({dup.Action.Describe()}). Disable or change that one first.";
        }
        if (err is not null)
        {
            _error.Text = err;
            return;
        }

        if (m.Block && id is { Kind: InputKind.Mouse, Code: (int)MouseButton.Left or (int)MouseButton.Right } && m.Enabled)
        {
            var answer = MessageBox.Show(this,
                $"This blocks normal {(MouseButton)id.Code} clicks everywhere while the mapping is enabled.\n\nToggle all mappings off any time with {(_host.Config.ToggleHotkey.Length > 0 ? _host.Config.ToggleHotkey : "the tray menu")}.\n\nContinue?",
                "InputForge", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
        }

        Result = m;
        DialogResult = DialogResult.OK;
    }
}
