using System.Runtime.CompilerServices;

namespace Wsr.Tests;

/// <summary>Some tests hold a thread on purpose. Without this .NET adds only one or two a second, and all other tests starve meanwhile.</summary>
internal static class EnoughThreads
{
#pragma warning disable CA2255 // Meant for exactly this: something for the whole test program before its first test.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Prepare() => ThreadPool.SetMinThreads(200, 200);
}
