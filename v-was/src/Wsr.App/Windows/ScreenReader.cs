using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Ui;

namespace Wsr.App.Windows;

/// <summary>
/// Shows the settings window to people who hear it: Narrator, NVDA and every other program that uses Windows' UI
/// Automation. After each drawing the window leaves a list of what is on it, and all questions are answered from that list,
/// on whatever thread they come. Nobody ever waits for the window, so a hanging screen reader cannot freeze it. What the
/// user wants done travels the other way as a message. Until the first question nothing here exists.
/// </summary>
internal static unsafe class ScreenReader
{
    /// <summary>Posted to the window when there is something for <see cref="TryTake"/>.</summary>
    public const uint Wish = User32.WM_APP + 21;

    /// <param name="Nodes">Without the box that somebody types in: Windows' own field lies there and speaks for itself, see <see cref="Name"/>.</param>
    internal sealed record Picture(nint Window, UiNode[] Nodes, int Focused);

    private const int Fine = 0, Gone = unchecked((int)0x80040201), Disabled = unchecked((int)0x80040200), NotPossible = unchecked((int)0x80131509), Refused = unchecked((int)0x80070005),
        NoSuchFace = unchecked((int)0x80004002), Failed = unchecked((int)0x80004005);
    private const uint WholeField = 0xFFFFFFFC;
    private static readonly Guid Labels = new("B5F8350B-0548-48B1-A6EE-88BD00B4A5E7"), LabelsFace = new("6E26E776-04F0-495D-80E4-3330352E3169"),
        NameLabel = new("608D3DF8-8128-4AA7-A428-F55E49267291"), HelpLabel = new("C831E11F-44DB-4A99-9768-CB8F978B7231");
    private static readonly ConcurrentQueue<UiAction> Wishes = new();
    private static readonly UiNode Root = new(0, -1, UiRole.Group, "", default);
    private static volatile Picture? _now;

    // ---- the window's side ----

    /// <summary>Windows asks on behalf of a program whether this window can describe itself (WM_GETOBJECT).</summary>
    public static bool IsQuestion(nint l) => (int)l == -25;

    public static nint Answer(nint window, nuint w, nint l)
    {
        _now ??= new Picture(window, [], 0);
        var root = FaceOf(0, SimpleFace);
        var answer = Automation.UiaReturnRawElementProvider(window, w, l, root);
        Drop(root);
        return answer;
    }

    /// <summary>The window was drawn. Tells the listeners what is different.</summary>
    public static void Show(Picture now)
    {
        var before = _now;
        _now = now;
        if (!Automation.UiaClientsAreListening()) return;
        if (before is null || !before.Nodes.Select(node => node.Id).SequenceEqual(now.Nodes.Select(node => node.Id))) Tell(0, root => Automation.UiaRaiseStructureChangedEvent((void*)root, 2, null, 0));
        if (now.Focused != 0 && now.Focused != before?.Focused && Find(now, now.Focused) is not null) Tell(now.Focused, node => Automation.UiaRaiseAutomationEvent((void*)node, 20005));
        if (before is null) return;
        var old = before.Nodes.ToDictionary(node => node.Id);
        foreach (var node in now.Nodes)
            if (node.Role != UiRole.Text && old.TryGetValue(node.Id, out var was) && (was.On != node.On || was.Value != node.Value)) TellChange(was, node);
    }

    /// <summary>Reads something aloud that appeared by itself.</summary>
    public static void Say(string text)
    {
        const int other = 4, mostRecentOnly = 3;
        try
        {
            if (Automation.UiaClientsAreListening()) Tell(0, root => Automation.UiaRaiseNotificationEvent((void*)root, other, mostRecentOnly, text, "message"));
        }
        catch (EntryPointNotFoundException)
        {
            // Windows before 2017.
        }
    }

    /// <summary>Only we know what Windows' text field is for. It is not joined with our own list: Windows gets stuck on that.</summary>
    public static void Name(nint field, UiNode box)
    {
        var labels = Com.Create(Labels, LabelsFace);
        var set = (delegate* unmanaged<nint, nint, uint, uint, Guid*, char*, int>)Com.Method(labels, 7);
        foreach (var (kind, text) in new[] { (NameLabel, box.Name), (HelpLabel, box.Help) })
            fixed (char* words = text) set(labels, field, WholeField, 0, &kind, words);
        Com.Release(ref labels);
    }

    /// <summary>Before the field is destroyed.</summary>
    public static void Unname(nint field)
    {
        var labels = Com.Create(Labels, LabelsFace);
        var kinds = stackalloc Guid[] { NameLabel, HelpLabel };
        ((delegate* unmanaged<nint, nint, uint, uint, Guid*, int, int>)Com.Method(labels, 9))(labels, field, WholeField, 0, kinds, 2);
        Com.Release(ref labels);
    }

    public static void Close(nint window)
    {
        if (_now is null) return;
        _now = null;
        Wishes.Clear();
        Automation.UiaReturnRawElementProvider(window, 0, 0, null);
    }

    public static bool TryTake(out UiAction action) => Wishes.TryDequeue(out action);

    private static void Tell(int id, Action<nint> tell)
    {
        var face = FaceOf(id, SimpleFace);
        tell((nint)face);
        Drop(face);
    }

    private static void TellChange(UiNode was, UiNode node)
    {
        const int toggleState = 30086, isSelected = 30079, isOpen = 30070, text = 30045, number = 30047;
        if (was.Value != node.Value) TellProperty(node.Id, text, default, Variant.Of(node.Value));
        if (was.Number.Now != node.Number.Now) TellProperty(node.Id, number, Variant.Of((double)was.Number.Now), Variant.Of((double)node.Number.Now));
        if (was.On == node.On) return;
        if (node.Role is UiRole.Entry or UiRole.Radio) TellProperty(node.Id, isSelected, Variant.Of(was.On), Variant.Of(node.On));
        else TellProperty(node.Id, node.Role == UiRole.Choice ? isOpen : toggleState, Variant.Of(was.On ? 1 : 0), Variant.Of(node.On ? 1 : 0));
    }

    private static void TellProperty(int id, int property, Variant before, Variant after)
    {
        Tell(id, face => Automation.UiaRaiseAutomationPropertyChangedEvent((void*)face, property, before, after));
        after.Free();
    }

    // ---- the answers ----

    private static int TypeOf(Picture now, UiNode node) => node.Role switch
    {
        UiRole.Button => 50000, UiRole.Switch => 50002, UiRole.Choice => 50003, UiRole.TextBox => 50004, UiRole.Table => 50008, UiRole.Meter => 50012, UiRole.Radio => 50013, UiRole.Slider => 50015,
        UiRole.Menu => 50018, UiRole.Text => 50020, UiRole.Group => 50026, _ => Find(now, node.Parent)?.Role == UiRole.Menu ? 50019 : 50007,
    };

    /// <summary>Which face of ours does what this pattern of Windows asks for, -1 = none.</summary>
    private static int FaceFor(int pattern, UiRole role) => (pattern, role) switch
    {
        (10000, UiRole.Button) => InvokeFace,
        (10015, UiRole.Switch) => ToggleFace,
        (10002, UiRole.TextBox or UiRole.Choice or UiRole.Slider or UiRole.Meter) => ValueFace,
        (10003, UiRole.Slider or UiRole.Meter) => RangeFace,
        (10010, UiRole.Entry or UiRole.Radio) => SelectionFace,
        (10005, UiRole.Choice) => ExpandFace,
        _ => -1,
    };

    private static Variant PropertyOf(Picture now, UiNode node, int property)
    {
        const int type = 30003, name = 30005, hasFocus = 30008, canFocus = 30009, enabled = 30010, automationId = 30011, help = 30013, isControl = 30016, isContent = 30017, isPassword = 30019, outOfSight = 30022, framework = 30024;
        return property switch
        {
            framework => Variant.Of("wesimracers"),
            _ when node.Id == 0 => default,
            name => Variant.Of(node.Role == UiRole.Text && node.Value.Length > 0 ? $"{node.Name}: {node.Value}" : node.Name),
            help => Variant.Of(node.Help),
            automationId => Variant.Of($"{node.Role}.{node.Name}"),
            type => Variant.Of(TypeOf(now, node)),
            hasFocus => Variant.Of(node.Id == now.Focused),
            canFocus => Variant.Of(node.Focusable),
            enabled => Variant.Of(node.Enabled),
            isControl or isContent => Variant.Of(true),
            isPassword => Variant.Of(node.Secret),
            outOfSight => Variant.Of(!node.InSight),
            _ => default,
        };
    }

    /// <summary>The element beside, above or below this one. The list is in reading order.</summary>
    private static UiNode? Neighbour(Picture now, UiNode node, int direction)
    {
        const int parent = 0, next = 1, previous = 2, first = 3, last = 4;
        var nodes = now.Nodes;
        var at = Array.IndexOf(nodes, node);
        return direction switch
        {
            parent when at >= 0 => Find(now, node.Parent),
            next when at >= 0 => Array.Find(nodes[(at + 1)..], other => other.Parent == node.Parent),
            previous when at >= 0 => Array.FindLast(nodes[..at], other => other.Parent == node.Parent),
            first => Array.Find(nodes, other => other.Parent == node.Id),
            last => Array.FindLast(nodes, other => other.Parent == node.Id),
            _ => null,
        };
    }

    private static UiNode? Find(Picture now, int id) => id == 0 ? Root : Array.Find(now.Nodes, node => node.Id == id);

    // ---- objects as Windows wants them ----
    // One block of memory per element, with one face for each interface. A face begins with the address of its table of
    // methods, which is all that COM asks for, and then leads back to the element.

    private const int SimpleFace = 0, FragmentFace = 1, RootFace = 2, InvokeFace = 3, ToggleFace = 4, ValueFace = 5, RangeFace = 6, SelectionFace = 7, ExpandFace = 8, FaceCount = 9;

    private struct Face { public nint* Methods; public Element* Owner; }

    [InlineArray(FaceCount)]
    private struct Faces { private Face _first; }

    private struct Element { public int References, Id; public Faces Faces; }

    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid[] Names =
    [
        new("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C"), new("F7063DA8-8359-439C-9297-BBC5299A7D87"), new("620CE2A5-AB8F-40A9-86CB-DE3C75599B58"),
        new("54FCB24B-E18E-47A2-B4D3-ECCBE77599A2"), new("56D00BD0-C4F4-433C-A836-1A52A57E0892"), new("C7935180-6FB3-4201-B174-7DF73ADBF64A"), new("36DC7AEF-33E6-4691-AFE1-2BE7274B3D33"),
        new("2ACAD808-B2D4-452D-A407-91FF1AD167B2"), new("D847D3A5-CAB0-4A98-8C32-ECB45C59AD24"),
    ];
    private static readonly nint** Tables = MakeTables();

    private static nint** MakeTables()
    {
        nint press = (nint)(delegate* unmanaged<Face*, int>)&Press, isOn = (nint)(delegate* unmanaged<Face*, int*, int>)&IsOn, step = (nint)(delegate* unmanaged<Face*, double*, int>)&Step;
        // The order within a line is the order in Windows' own definition.
        nint[][] methods =
        [
            [(nint)(delegate* unmanaged<Face*, int*, int>)&Options, (nint)(delegate* unmanaged<Face*, int, void**, int>)&Pattern, (nint)(delegate* unmanaged<Face*, int, Variant*, int>)&Property, (nint)(delegate* unmanaged<Face*, void**, int>)&Host],
            [(nint)(delegate* unmanaged<Face*, int, void**, int>)&Navigate, (nint)(delegate* unmanaged<Face*, nint*, int>)&RuntimeId, (nint)(delegate* unmanaged<Face*, ScreenBox*, int>)&Bounds, (nint)(delegate* unmanaged<Face*, nint*, int>)&InnerWindows,
                (nint)(delegate* unmanaged<Face*, int>)&TakeFocus, (nint)(delegate* unmanaged<Face*, void**, int>)&FragmentRoot],
            [(nint)(delegate* unmanaged<Face*, double, double, void**, int>)&FromPoint, (nint)(delegate* unmanaged<Face*, void**, int>)&Focused],
            [press],
            [press, isOn],
            [(nint)(delegate* unmanaged<Face*, char*, int>)&SetText, (nint)(delegate* unmanaged<Face*, nint*, int>)&Text, (nint)(delegate* unmanaged<Face*, int*, int>)&IsTextFixed],
            [(nint)(delegate* unmanaged<Face*, double, int>)&SetNumber, (nint)(delegate* unmanaged<Face*, double*, int>)&Number, (nint)(delegate* unmanaged<Face*, int*, int>)&IsNumberFixed, (nint)(delegate* unmanaged<Face*, double*, int>)&Max, (nint)(delegate* unmanaged<Face*, double*, int>)&Min, step, step],
            [press, press, (nint)(delegate* unmanaged<Face*, int>)&Unselect, isOn, (nint)(delegate* unmanaged<Face*, void**, int>)&Container],
            [(nint)(delegate* unmanaged<Face*, int>)&Open, (nint)(delegate* unmanaged<Face*, int>)&Shut, isOn],
        ];
        var tables = (nint**)NativeMemory.Alloc(FaceCount, (nuint)sizeof(nint*));
        for (var i = 0; i < FaceCount; i++)
        {
            const int common = 3;
            tables[i] = (nint*)NativeMemory.Alloc((nuint)(common + methods[i].Length), (nuint)sizeof(nint));
            tables[i][0] = (nint)(delegate* unmanaged<Face*, Guid*, void**, int>)&QueryInterface;
            tables[i][1] = (nint)(delegate* unmanaged<Face*, uint>)&AddReference;
            tables[i][2] = (nint)(delegate* unmanaged<Face*, uint>)&Release;
            methods[i].CopyTo(new Span<nint>(tables[i] + common, methods[i].Length));
        }
        return tables;
    }

    /// <summary>A new element, already counted once for whoever gets it. Two for the same thing are fine: Windows compares their numbers.</summary>
    private static void* FaceOf(int id, int face)
    {
        var element = (Element*)NativeMemory.Alloc((nuint)sizeof(Element));
        (element->References, element->Id) = (1, id);
        var faces = (Face*)&element->Faces;
        for (var i = 0; i < FaceCount; i++) faces[i] = new Face { Methods = Tables[i], Owner = element };
        return faces + face;
    }

    private static uint Drop(void* face)
    {
        var owner = ((Face*)face)->Owner;
        var left = Interlocked.Decrement(ref owner->References);
        if (left == 0) NativeMemory.Free(owner);
        return (uint)left;
    }

    /// <summary>Every answer goes through here: from the present list, or "gone" when the page has changed since. An exception would end the app, so none gets out.</summary>
    private static int Read<T>(Face* self, T* answer, Func<Picture, UiNode, T> read) where T : unmanaged
    {
        *answer = default;
        try
        {
            if (_now is not { } now || Find(now, self->Owner->Id) is not { } node) return Gone;
            *answer = read(now, node);
            return Fine;
        }
        catch (Exception)
        {
            return Failed;
        }
    }

    private static int Do(Face* self, UiActionKind kind, float number = 0, string text = "")
    {
        if (_now is not { } now || Find(now, self->Owner->Id) is not { } node) return Gone;
        if (!node.Enabled) return Disabled;
        Wishes.Enqueue(new UiAction(node.Id, kind, number, text));
        User32.PostMessage(now.Window, Wish, 0, 0);
        return Fine;
    }

    // ---- every interface ----

    [UnmanagedCallersOnly]
    private static int QueryInterface(Face* self, Guid* wanted, void** found)
    {
        *found = null;
        var owner = self->Owner;
        for (var i = 0; i < FaceCount; i++)
        {
            if (*wanted != Names[i] && (i != SimpleFace || *wanted != Unknown)) continue;
            if (i == RootFace && owner->Id != 0) return NoSuchFace;
            Interlocked.Increment(ref owner->References);
            *found = (Face*)&owner->Faces + i;
            return Fine;
        }
        return NoSuchFace;
    }

    [UnmanagedCallersOnly]
    private static uint AddReference(Face* self) => (uint)Interlocked.Increment(ref self->Owner->References);

    [UnmanagedCallersOnly]
    private static uint Release(Face* self) => Drop(self);

    // ---- IRawElementProviderSimple ----

    [UnmanagedCallersOnly]
    private static int Options(Face* self, int* options)
    {
        const int answersFromInsideTheApp = 2;
        *options = answersFromInsideTheApp;
        return Fine;
    }

    [UnmanagedCallersOnly]
    private static int Pattern(Face* self, int pattern, void** face) =>
        Read(self, (nint*)face, (_, node) => FaceFor(pattern, node.Role) is >= 0 and var number ? (nint)FaceOf(node.Id, number) : 0);

    [UnmanagedCallersOnly]
    private static int Property(Face* self, int property, Variant* value) => Read(self, value, (now, node) => PropertyOf(now, node, property));

    /// <summary>What Windows itself knows about our window.</summary>
    [UnmanagedCallersOnly]
    private static int Host(Face* self, void** provider) => Read(self, (nint*)provider, static (now, node) =>
    {
        void* host = null;
        if (node.Id == 0) Automation.UiaHostProviderFromHwnd(now.Window, &host);
        return (nint)host;
    });

    // ---- IRawElementProviderFragment ----

    [UnmanagedCallersOnly]
    private static int Navigate(Face* self, int direction, void** face) => Read(self, (nint*)face, (now, node) => Neighbour(now, node, direction) is { } found ? (nint)FaceOf(found.Id, FragmentFace) : 0);

    [UnmanagedCallersOnly]
    private static int RuntimeId(Face* self, nint* array) => Read(self, array, static (_, node) =>
    {
        if (node.Id == 0) return 0;
        const ushort wholeNumbers = 3;
        var id = Automation.SafeArrayCreateVector(wholeNumbers, 0, 2);
        int belowTheWindow = 3, own = node.Id;
        Automation.SafeArrayPutElement(id, 0, &belowTheWindow);
        Automation.SafeArrayPutElement(id, 1, &own);
        return id;
    });

    [UnmanagedCallersOnly]
    private static int Bounds(Face* self, ScreenBox* box) => Read(self, box, static (now, node) =>
    {
        Point32 corner = default;
        if (node.Id == 0 || !User32.ClientToScreen(now.Window, ref corner)) return default;
        return new ScreenBox { X = corner.X + node.Box.X, Y = corner.Y + node.Box.Y, Width = node.Box.Width, Height = node.Box.Height };
    });

    [UnmanagedCallersOnly]
    private static int InnerWindows(Face* self, nint* array)
    {
        *array = 0;
        return Fine;
    }

    [UnmanagedCallersOnly]
    private static int TakeFocus(Face* self) => Do(self, UiActionKind.Focus);

    [UnmanagedCallersOnly]
    private static int FragmentRoot(Face* self, void** face) => Read(self, (nint*)face, static (_, _) => (nint)FaceOf(0, RootFace));

    // ---- IRawElementProviderFragmentRoot ----

    [UnmanagedCallersOnly]
    private static int FromPoint(Face* self, double x, double y, void** face) => Read(self, (nint*)face, (now, _) =>
    {
        var at = new Point32 { X = (int)x, Y = (int)y };
        User32.ScreenToClient(now.Window, ref at);
        return Array.FindLast(now.Nodes, node => node.InSight && node.Box.Contains(at.X, at.Y)) is { } found ? (nint)FaceOf(found.Id, FragmentFace) : 0;
    });

    [UnmanagedCallersOnly]
    private static int Focused(Face* self, void** face) => Read(self, (nint*)face, static (now, _) => now.Focused != 0 && Find(now, now.Focused) is not null ? (nint)FaceOf(now.Focused, FragmentFace) : 0);

    // ---- what can be done with the controls ----

    [UnmanagedCallersOnly]
    private static int Press(Face* self) => Do(self, UiActionKind.Press);

    [UnmanagedCallersOnly]
    private static int Open(Face* self) => IsOpen(self) ? Fine : Do(self, UiActionKind.Press);

    [UnmanagedCallersOnly]
    private static int Shut(Face* self) => IsOpen(self) ? Do(self, UiActionKind.Close) : Fine;

    private static bool IsOpen(Face* self) => _now is { } now && Find(now, self->Owner->Id) is { On: true };

    /// <summary>Something is always chosen.</summary>
    [UnmanagedCallersOnly]
    private static int Unselect(Face* self) => NotPossible;

    [UnmanagedCallersOnly]
    private static int IsOn(Face* self, int* on) => Read(self, on, static (_, node) => node.On ? 1 : 0);

    [UnmanagedCallersOnly]
    private static int Container(Face* self, void** face) => Read(self, (nint*)face, static (_, node) => (nint)FaceOf(node.Parent, SimpleFace));

    [UnmanagedCallersOnly]
    private static int IsTextFixed(Face* self, int* isFixed) => Read(self, isFixed, static (_, node) => node.Role == UiRole.TextBox ? 0 : 1);

    [UnmanagedCallersOnly]
    private static int IsNumberFixed(Face* self, int* isFixed) => Read(self, isFixed, static (_, node) => node.Role == UiRole.Slider ? 0 : 1);

    [UnmanagedCallersOnly]
    private static int SetText(Face* self, char* text) => _now is { } now && Find(now, self->Owner->Id)?.Role == UiRole.TextBox ? Do(self, UiActionKind.Set, text: new string(text)) : NotPossible;

    /// <summary>The same answer as from Windows' own password field: nobody gets the text.</summary>
    [UnmanagedCallersOnly]
    private static int Text(Face* self, nint* text)
    {
        *text = 0;
        return _now is { } now && Find(now, self->Owner->Id) is { Secret: true } ? Refused : Read(self, text, static (_, node) => Marshal.StringToBSTR(node.Value));
    }

    [UnmanagedCallersOnly]
    private static int SetNumber(Face* self, double number) =>
        _now is { } now && Find(now, self->Owner->Id) is { Role: UiRole.Slider } slider && number >= slider.Number.Min && number <= slider.Number.Max ? Do(self, UiActionKind.Set, (float)number) : NotPossible;

    [UnmanagedCallersOnly]
    private static int Number(Face* self, double* number) => Read(self, number, static (_, node) => node.Number.Now);

    [UnmanagedCallersOnly]
    private static int Max(Face* self, double* number) => Read(self, number, static (_, node) => node.Number.Max);

    [UnmanagedCallersOnly]
    private static int Min(Face* self, double* number) => Read(self, number, static (_, node) => node.Number.Min);

    [UnmanagedCallersOnly]
    private static int Step(Face* self, double* number) => Read(self, number, static (_, node) => node.Number.Step);
}
