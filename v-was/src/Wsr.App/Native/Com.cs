using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>
/// Uses objects of Windows through their tables of methods, without wrappers. The number of a method is its place in the
/// interface as the Windows headers list it; 0 to 2 are the same for all.
/// </summary>
internal static unsafe partial class Com
{
    /// <summary>Makes them usable on every thread, so that no thread has to sign in and out.</summary>
    static Com() => CoIncrementMTAUsage(out _);

    public static nint Create(in Guid type, in Guid face)
    {
        const uint anywhere = 23;
        Check(CoCreateInstance(type, 0, anywhere, face, out var made));
        return made;
    }

    public static void* Method(nint instance, int number) => (*(void***)instance)[number];

    public static nint Query(nint instance, in Guid face)
    {
        nint found;
        fixed (Guid* id = &face) Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Method(instance, 0))(instance, id, &found));
        return found;
    }

    public static void Release(ref nint instance)
    {
        if (instance != 0) ((delegate* unmanaged<nint, uint>)Method(instance, 2))(instance);
        instance = 0;
    }

    public static void Release(List<nint> instances)
    {
        foreach (ref var instance in CollectionsMarshal.AsSpan(instances)) Release(ref instance);
        instances.Clear();
    }

    public static void Check(int result)
    {
        if (result < 0) throw new ExternalException($"Windows answered with error 0x{result:X8}.", result);
    }

    /// <summary>Copies a text that Windows made for us and gives its memory back.</summary>
    public static string TakeText(char* text)
    {
        var copy = new string(text);
        CoTaskMemFree((nint)text);
        return copy;
    }

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint where, in Guid face, out nint made);

    [LibraryImport("ole32")]
    private static partial void CoTaskMemFree(nint memory);

    [LibraryImport("ole32")]
    private static partial int CoIncrementMTAUsage(out nint cookie);
}
