using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Tools;

/// <summary>What Windows tells a screen reader about one thing in a window.</summary>
/// <param name="Value">Null when it has none or keeps it to itself.</param>
internal sealed record HeardThing(int Type, string Name, string? Value, string Help, bool Password);

/// <summary>
/// A very small screen reader. It asks Windows about one of our own windows from a thread of its own, as Narrator does from
/// outside, so tests find out what really arrives there. The thread of the window must keep running meanwhile.
/// </summary>
internal static unsafe partial class SmallReader
{
    /// <summary>Ways to use a thing: their number at Windows, and the interface that has the method for it at place 3.</summary>
    public static readonly (int Number, Guid Face) Button = (10000, new("FB377FBE-8EA6-46D5-9C73-6499642D3059")), Switch = (10015, new("94CF8058-9B8D-4AB9-8BFD-4CD0A33C8C70"));
    private static readonly Guid Client = new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), ClientFace = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    public static readonly List<string> Trace = [];
    private static int _depth;

    [LibraryImport("ole32")]
    private static partial int CoInitializeEx(nint reserved, uint kind);

    [LibraryImport("ole32")]
    private static partial void CoUninitialize();

    /// <summary>Everything in the window, in reading order.</summary>
    public static List<HeardThing> Listen(nint window)
    {
        var heard = new List<HeardThing>();
        Visit(window, (_, thing) => { heard.Add(thing); return false; });
        return heard;
    }

    /// <summary>False when there is no such thing, or when it cannot be used in this way.</summary>
    public static bool Press(nint window, string name, (int Number, Guid Face) how)
    {
        var done = false;
        Visit(window, (element, thing) =>
        {
            if (thing.Name != name) return false;
            nint found = 0, way = 0;
            var face = how.Face;
            ((delegate* unmanaged<nint, int, nint*, int>)Com.Method(element, 16))(element, how.Number, &found);
            if (found == 0) return false;
            ((delegate* unmanaged<nint, Guid*, nint*, int>)Com.Method(found, 0))(found, &face, &way);
            done = way != 0 && ((delegate* unmanaged<nint, int>)Com.Method(way, 3))(way) >= 0;
            Com.Release(way);
            Com.Release(found);
            return true;
        });
        return done;
    }

    /// <summary>Goes through the window until the visitor has found what it wants.</summary>
    private static void Visit(nint window, Func<nint, HeardThing, bool> visit)
    {
        const uint anyThread = 0;
        CoInitializeEx(0, anyThread);
        nint client = Com.Create(Client, ClientFace), top = 0, everything = 0, walker = 0;
        try
        {
            Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(client, 6))(client, window, &top));
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(client, 21))(client, &everything));
            Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(client, 13))(client, everything, &walker));
            Walk(walker, top, visit);
        }
        finally
        {
            Com.Release(walker);
            Com.Release(everything);
            Com.Release(top);
            Com.Release(client);
            CoUninitialize();
        }
    }

    private static bool Walk(nint walker, nint element, Func<nint, HeardThing, bool> visit)
    {
        const int type = 30003, name = 30005, help = 30013, password = 30019, value = 30045;
        Trace.Add($"{new string(' ', _depth)}> {Number(element, type)} {Text(element, name)}");
        if (Trace.Count > 300) return true;
        _depth++;
        if (visit(element, new HeardThing(Number(element, type), Text(element, name) ?? "", Text(element, value), Text(element, help) ?? "", Number(element, password) != 0))) return true;
        nint child = 0;
        ((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(walker, 4))(walker, element, &child);
        while (child != 0)
        {
            var found = Walk(walker, child, visit);
            nint next = 0;
            if (!found) ((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(walker, 6))(walker, child, &next);
            Com.Release(child);
            if (found) return true;
            child = next;
        }
        _depth--;
        return false;
    }

    private static Variant Ask(nint element, int property)
    {
        const int withoutDefaults = 1;
        Variant answer = default;
        ((delegate* unmanaged<nint, int, int, Variant*, int>)Com.Method(element, 11))(element, property, withoutDefaults, &answer);
        return answer;
    }

    private static int Number(nint element, int property) => Ask(element, property) is { Type: 3 or 11 } answer ? answer.Type == 11 ? (short)answer.Value : (int)answer.Value : 0;

    private static string? Text(nint element, int property)
    {
        const ushort text = 8;
        if (Ask(element, property) is not { Type: text } answer) return null;
        // Windows writes an empty text as no text at all.
        if (answer.Value == 0) return "";
        var found = Marshal.PtrToStringBSTR(answer.Value);
        Marshal.FreeBSTR(answer.Value);
        return found;
    }
}
