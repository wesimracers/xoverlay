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

    public static Variant Of(double number) => new() { Type = 5, Value = (nint)BitConverter.DoubleToInt64Bits(number) };

    /// <summary>As an answer it belongs to whoever asked. Everywhere else: <see cref="Free"/>.</summary>
    public static Variant Of(string text) => new() { Type = 8, Value = Marshal.StringToBSTR(text) };

    public readonly void Free()
    {
        if (Type == 8) Marshal.FreeBSTR(Value);
    }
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
