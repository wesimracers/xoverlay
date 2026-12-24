using System.Runtime.InteropServices;

namespace Wsr.App.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct ScreenBox { public double X, Y, Width, Height; }

/// <summary>Windows' box for a value of any type. Empty = "ask somebody else".</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Variant
{
    public ushort Type;
    private readonly ushort _reserved0, _reserved1, _reserved2;
    public nint Value;
    private readonly nint _rest;

    public static Variant Of(int number) => new() { Type = 3, Value = (nint)(uint)number };

    public static Variant Of(bool value) => new() { Type = 11, Value = value ? 0xFFFF : 0 };

    /// <summary>Whoever receives it frees the text.</summary>
    public static Variant Of(string text) => new() { Type = 8, Value = Marshal.StringToBSTR(text) };
}

/// <summary>Windows' link to screen readers. Loaded when the first one asks.</summary>
internal static unsafe partial class Automation
{
    [LibraryImport("uiautomationcore")]
    public static partial nint UiaReturnRawElementProvider(nint window, nuint w, nint l, void* provider);

    [LibraryImport("uiautomationcore")]
    public static partial int UiaHostProviderFromHwnd(nint window, void** provider);

    [LibraryImport("uiautomationcore")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UiaClientsAreListening();

    [LibraryImport("uiautomationcore")]
    public static partial int UiaRaiseAutomationEvent(void* provider, int what);

    [LibraryImport("uiautomationcore")]
    public static partial int UiaRaiseAutomationPropertyChangedEvent(void* provider, int property, Variant before, Variant after);

    [LibraryImport("uiautomationcore")]
    public static partial int UiaRaiseStructureChangedEvent(void* provider, int kind, int* runtimeId, int length);

    [LibraryImport("uiautomationcore", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(System.Runtime.InteropServices.Marshalling.BStrStringMarshaller))]
    public static partial int UiaRaiseNotificationEvent(void* provider, int kind, int processing, string text, string id);

    [LibraryImport("oleaut32")]
    public static partial nint SafeArrayCreateVector(ushort type, int first, uint count);

    [LibraryImport("oleaut32")]
    public static partial int SafeArrayPutElement(nint array, in int index, void* value);
}
