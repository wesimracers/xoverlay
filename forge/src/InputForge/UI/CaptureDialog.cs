using InputForge.Core;

namespace InputForge.UI;

/// <summary>
/// Modal "press something" dialog.
/// DetectInput: returns the first key / mouse button (except left click) / controller button / wheel notch.
/// RecordCombo: records a keyboard combo; finishes when all keys are released. Keys are blocked while recording,
/// so Win, Alt+Tab etc. can be recorded without triggering.
/// </summary>
internal sealed class CaptureDialog : Form
{
    public enum Mode { DetectInput, RecordCombo }

    private readonly AppHost _host;
    private readonly Mode _mode;
    private readonly Label _live;
    private readonly List<int> _comboOrder = new();
    private readonly HashSet<int> _comboDown = new();
    private readonly object _gate = new();
    private bool _done;

    public InputId? DetectedInput { get; private set; }
    public string? RecordedCombo { get; private set; }

    public CaptureDialog(AppHost host, Mode mode)
    {
        _host = host;
        _mode = mode;
        Text = mode == Mode.DetectInput ? "Detect input" : "Record key combo";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        KeyPreview = false;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        var prompt = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            Font = new Font(Font.FontFamily, 11f, FontStyle.Bold),
            Text = mode == Mode.DetectInput
                ? "Press the key, mouse button or wheel / controller button you want to map."
                : "Press the key combination (e.g. hold Ctrl+Shift, press Esc), then release all keys.",
        };
        var hint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            ForeColor = SystemColors.GrayText,
            Text = mode == Mode.DetectInput
                ? "Left click is ignored here so you can press Cancel. To map left click, type Mouse:Left in the input box."
                : "Keys are blocked while recording, so Win / Alt combos will not trigger.",
            Margin = new Padding(0, 6, 0, 6),
        };
        _live = new Label { AutoSize = true, Font = new Font(FontFamily.GenericMonospace, 11f), Text = "…waiting…", Margin = new Padding(0, 6, 0, 12) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, Anchor = AnchorStyles.Right };
        layout.Controls.Add(prompt);
        layout.Controls.Add(hint);
        layout.Controls.Add(_live);
        layout.Controls.Add(cancel);
        Controls.Add(layout);
        CancelButton = null; // Esc must be capturable; Cancel is clicked with the mouse.
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _host.BeginCapture(OnInput);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _host.EndCapture();
        base.OnFormClosed(e);
    }

    /// <summary>Runs on hook/controller threads. Must be quick.</summary>
    private bool OnInput(InputEvent e)
    {
        lock (_gate)
        {
            if (_done) return e.Input.Kind == InputKind.Keyboard && _mode == Mode.RecordCombo;
            return _mode == Mode.DetectInput ? Detect(e) : Record(e);
        }
    }

    private bool Detect(InputEvent e)
    {
        if (e.Phase == InputPhase.Up) return false;
        if (e.Input is { Kind: InputKind.Mouse, Code: (int)MouseButton.Left }) return false;
        _done = true;
        var id = e.Input;
        BeginInvoke(() =>
        {
            DetectedInput = id;
            _live.Text = id.ToString();
            DialogResult = DialogResult.OK;
        });
        return true;
    }

    private bool Record(InputEvent e)
    {
        if (e.Input.Kind != InputKind.Keyboard) return false;
        int vk = KeyNames.GenericModifier(e.Input.Code); // LCtrl/RCtrl -> Ctrl etc.
        if (e.Phase == InputPhase.Down)
        {
            if (!_comboOrder.Contains(vk)) _comboOrder.Add(vk);
            _comboDown.Add(vk);
        }
        else if (e.Phase == InputPhase.Up)
        {
            _comboDown.Remove(vk);
        }
        var text = KeyNames.FormatCombo(_comboOrder);
        bool finished = _comboDown.Count == 0 && _comboOrder.Count > 0;
        if (finished) _done = true;
        BeginInvoke(() =>
        {
            _live.Text = text;
            if (finished)
            {
                RecordedCombo = text;
                DialogResult = DialogResult.OK;
            }
        });
        return true;
    }
}
