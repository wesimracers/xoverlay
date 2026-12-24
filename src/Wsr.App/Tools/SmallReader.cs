using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Tools;

/// <summary>What Windows tells a screen reader about one thing in a window.</summary>
/// <param name="Value">Null when it has none or keeps it to itself.</param>
internal sealed record HeardThing(int Type, string Name, string? Value, string Help, bool Password, bool Enabled);

/// <summary>
/// A very small screen reader. It asks Windows about one of our own windows from a thread of its own, as Narrator does from
/// outside, so tests find out what really arrives there. The thread of the window must keep running meanwhile.
/// </summary>
internal static unsafe partial class SmallReader
{
    private static readonly Guid Client = new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), ClientFace = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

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

    /// <summary>Uses one of the ways in which Windows lets a screen reader press something. False when there is no such thing.</summary>
    /// <param name="pattern">10000 press, 10015 switch, 10005 open, 10010 choose.</param>
    public static bool Press(nint window, string name, int pattern)
    {
        var done = false;
        Visit(window, (element, thing) =>
        {
            if (thing.Name != name) return false;
            nint way = 0;
            ((delegate* unmanaged<nint, int, nint*, int>)Com.Method(element, 16))(element, pattern, &way);
            if (way == 0) return false;
            done = ((delegate* unmanaged<nint, int>)Com.Method(way, 3))(way) >= 0;
            Com.Release(way);
            return true;
        });
        return done;
    }

    /// <summary>Goes through the window until the visitor has found what it wants.</summary>
    private static void Visit(nint window, Func<nint, HeardThing, bool> visit)
    {
        const uint anyThread = 0;
        CoInitializeEx(0, anyThread);
        nint client = Com.Create(Client, ClientFace), top = 0, walker = 0;
        try
        {
            Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(client, 6))(client, window, &top));
            if (((delegate* unmanaged<nint, nint*, int>)Com.Method(client, 16))(client, &walker) < 0) walker = OwnWalker(client);
            Walk(walker, top, visit);
        }
        finally
        {
            Com.Release(walker);
            Com.Release(top);
            Com.Release(client);
            CoUninitialize();
        }
    }

    private static nint OwnWalker(nint client)
    {
        nint everything = 0, walker = 0;
        Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(client, 21))(client, &everything));
        Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(client, 13))(client, everything, &walker));
        Com.Release(everything);
        return walker;
    }

    private static bool Walk(nint walker, nint element, Func<nint, HeardThing, bool> visit)
    {
        const int type = 30003, name = 30005, enabled = 30010, help = 30013, password = 30019, value = 30045;
        if (visit(element, new HeardThing(Number(element, type), Text(element, name) ?? "", Text(element, value), Text(element, help) ?? "", Number(element, password) != 0, Number(element, enabled) != 0))) return true;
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
        var found = Marshal.PtrToStringBSTR(answer.Value);
        Marshal.FreeBSTR(answer.Value);
        return found;
    }
}
