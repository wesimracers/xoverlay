using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <summary>What a piece of a page is, for people who hear it instead of seeing it. An entry belongs to the menu, table or list it is in.</summary>
public enum UiRole : byte { Text, Group, Button, Switch, Slider, Meter, Choice, Radio, Menu, Table, Entry, TextBox }

/// <param name="Id">The same for the same thing on every drawing, never 0.</param>
/// <param name="Parent">0 = the page itself.</param>
/// <param name="Box">Within the window, also when it is scrolled out of sight.</param>
public sealed record UiNode(int Id, int Parent, UiRole Role, string Name, Box Box)
{
    public string Help { get; init; } = "";
    /// <summary>What it is set to, as the user sees it. Always empty for a secret box.</summary>
    public string Value { get; init; } = "";
    /// <summary>Switched on, chosen or opened.</summary>
    public bool On { get; init; }
    public bool Enabled { get; init; } = true;
    public bool Focusable { get; init; }
    public bool Secret { get; init; }
    public bool InSight { get; init; }
    /// <summary>For sliders and meters.</summary>
    public (float Now, float Min, float Max, float Step) Number { get; init; }
    /// <summary>What a list offers, also while it is closed.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];
}

public enum UiActionKind : byte { None, Press, Focus, Set, Close }

/// <summary>Something a screen reader does for its user. Set carries the number for a slider, the text for a box or the title for a list; Close is for an open list.</summary>
public readonly record struct UiAction(int Id, UiActionKind Kind, float Number = 0, string Text = "");

public sealed partial class Ui
{
    private readonly Stack<int> _groups = new();
    private readonly HashSet<int> _described = [];
    private UiAction _asked;

    /// <summary>The page as a list in reading order. Null, and free of any cost, until a screen reader asks: then put an empty list here.</summary>
    public List<UiNode>? Nodes { get; set; }

    /// <summary>The control that has the keyboard, 0 = none.</summary>
    public int Focused => _focus;

    /// <summary>The next drawing does this as if the user had done it.</summary>
    public void Act(UiAction action) => _asked = action;

    private bool Asked(int id, UiActionKind kind) => _asked.Kind == kind && _asked.Id == id;

    /// <summary>Says what a control is. The toolkit does it for its own; a page does it for what it draws itself with <see cref="Interact"/>.</summary>
    /// <param name="value">What it is set to, in words.</param>
    public void Describe(int id, UiRole role, string name, Box box, string value = "", bool on = false, bool enabled = true, bool focusable = true, int parent = 0)
    {
        if (Nodes is not null) Describe(new UiNode(id, parent, role, name, box) { Value = value, On = on, Enabled = enabled, Focusable = focusable && enabled });
    }

    private void DescribeText(string text, Box box, string value = "")
    {
        if (Nodes is { } nodes && text.Length > 0) Describe(new UiNode(HashCode.Combine(_scope, text, nodes.Count), 0, UiRole.Text, text, box) { Value = value });
    }

    private void Describe(UiNode node)
    {
        var nodes = Nodes!;
        // A row writes its title and help first. The control in it bears the same name and takes both over, so nothing is read twice.
        if (nodes.Count > 0 && nodes[^1] is { Role: UiRole.Text, Value: "" } title && title.Name == node.Name)
        {
            nodes.RemoveAt(nodes.Count - 1);
            _described.Remove(title.Id);
            if (title.Help.Length > 0) node = node with { Help = title.Help };
        }
        var id = node.Id;
        // Two pieces with one number would send a screen reader round in circles.
        while (id == 0 || !_described.Add(id)) id++;
        nodes.Add(node with { Id = id, Parent = node.Parent != 0 || _groups.Count == 0 ? node.Parent : nodes[_groups.Peek()].Id, InSight = node.Box.Overlaps(List.Clip) });
    }

    private void BeginGroup(string title)
    {
        if (Nodes is not { } nodes) return;
        Describe(new UiNode(HashCode.Combine(_scope, "group"), 0, UiRole.Group, title, default));
        _groups.Push(nodes.Count - 1);
    }

    /// <summary>The size of a group is known only at its end. One that stayed empty is taken back.</summary>
    private void EndGroup(Box box)
    {
        if (Nodes is not { } nodes || !_groups.TryPop(out var at)) return;
        if (at == nodes.Count - 1) nodes.RemoveAt(at);
        else nodes[at] = nodes[at] with { Box = box, InSight = box.Overlaps(List.Clip) };
    }
}
