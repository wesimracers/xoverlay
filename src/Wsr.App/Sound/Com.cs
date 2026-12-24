using System.Runtime.InteropServices;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>
/// Calls into Windows' objects through their tables of methods. The number of a method is its place in the interface as
/// Microsoft's header files list it, the three basic methods included.
/// </summary>
internal static unsafe partial class Com
{
    /// <summary>Windows keeps its free-threaded room open for every thread of ours, so no thread has to enter and leave it.</summary>
    static Com() => CoIncrementMTAUsage(out _);

    public static nint Create(in Guid type, in Guid contract)
    {
        const uint insideOrLocalServer = 1 | 4;
        Check(CoCreateInstance(type, 0, insideOrLocalServer, contract, out var made));
        return made;
    }

    public static void* Method(nint instance, int number) => (*(void***)instance)[number];

    public static nint Query(nint instance, in Guid contract)
    {
        nint found;
        fixed (Guid* id = &contract) Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Method(instance, 0))(instance, id, &found));
        return found;
    }

    public static void Release(ref nint instance)
    {
        if (instance != 0) ((delegate* unmanaged<nint, uint>)Method(instance, 2))(instance);
        instance = 0;
    }

    public static void Release(List<nint> instances)
    {
        foreach (var one in instances)
        {
            var instance = one;
            Release(ref instance);
        }
        instances.Clear();
    }

    public static void Check(int result)
    {
        if (result < 0) throw new SoundException(result);
    }

    /// <summary>Copies a text that Windows made for us and gives its memory back.</summary>
    public static string TakeText(char* text)
    {
        var copy = new string(text);
        CoTaskMemFree((nint)text);
        return copy;
    }

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint where, in Guid contract, out nint made);

    [LibraryImport("ole32")]
    private static partial void CoTaskMemFree(nint memory);

    [LibraryImport("ole32")]
    private static partial int CoIncrementMTAUsage(out nint cookie);
}
