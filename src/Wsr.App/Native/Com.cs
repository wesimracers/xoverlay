using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>
/// Uses objects of Windows through their tables of methods, without wrappers. The number of a method is its place in the
/// interface as the Windows headers list it; 0 to 2 are the same for all.
/// </summary>
internal static unsafe partial class Com
{
    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint where, in Guid face, out nint made);

    [LibraryImport("ole32")]
    public static partial void CoTaskMemFree(nint memory);

    public static nint Create(in Guid type, in Guid face)
    {
        const uint insideThisProgram = 1;
        Check(CoCreateInstance(type, 0, insideThisProgram, face, out var made));
        return made;
    }

    public static void* Method(nint instance, int number) => (*(void***)instance)[number];

    public static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged<nint, uint>)Method(instance, 2))(instance);
    }

    public static void Check(int result)
    {
        if (result < 0) throw new ExternalException($"Windows answered with error 0x{result:X8}.", result);
    }
}
