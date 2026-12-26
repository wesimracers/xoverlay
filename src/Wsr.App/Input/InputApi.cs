using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Input;

[StructLayout(LayoutKind.Sequential)]
internal struct KeyHit { public uint Key, Scan, Flags, Time; public nuint Extra; }

[StructLayout(LayoutKind.Sequential)]
internal struct MouseHit { public Point32 At; public uint Data, Flags, Time; public nuint Extra; }

/// <summary>One event for SendInput. Key and mouse share the same memory.</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct SentInput
{
    [FieldOffset(0)] public uint Type;
    [FieldOffset(8)] public ushort Key;
    [FieldOffset(10)] public ushort Scan;
    [FieldOffset(12)] public uint KeyFlags;
    [FieldOffset(24)] public nuint KeyExtra;
    [FieldOffset(16)] public uint MouseData;
    [FieldOffset(20)] public uint MouseFlags;
    [FieldOffset(32)] public nuint MouseExtra;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawDevice { public ushort Page, Usage; public uint Flags; public nint Window; }

[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct RawEvent
{
    /// <summary>0 mouse, 1 keyboard.</summary>
    [FieldOffset(0)] public uint Type;
    [FieldOffset(28)] public ushort MouseButtons;
    [FieldOffset(30)] public short MouseWheel;
    [FieldOffset(44)] public uint MouseExtra;
    [FieldOffset(24)] public ushort KeyScan;
    [FieldOffset(26)] public ushort KeyFlags;
    [FieldOffset(30)] public ushort Key;
    [FieldOffset(36)] public uint KeyExtra;
}

[StructLayout(LayoutKind.Sequential)]
internal struct HidAttributes { public uint Size; public ushort Vendor, Product, Version; }

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct HidCaps
{
    [FieldOffset(0)] public ushort Usage;
    [FieldOffset(2)] public ushort Page;
    [FieldOffset(4)] public ushort InputBytes;
    [FieldOffset(46)] public ushort ButtonCaps;
    [FieldOffset(48)] public ushort ValueCaps;
}

/// <summary>A group of buttons (HIDP_BUTTON_CAPS). Without a range First is the only one.</summary>
[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct HidButtons
{
    [FieldOffset(0)] public ushort Page;
    [FieldOffset(2)] public byte Report;
    [FieldOffset(4)] public ushort Kind;
    [FieldOffset(6)] public ushort Link;
    [FieldOffset(12)] public byte IsRange;
    [FieldOffset(56)] public ushort First;
    [FieldOffset(58)] public ushort Last;

    /// <summary>The report holds the numbers of the pressed buttons, not one bit for each.</summary>
    public readonly bool IsList => (Kind & 2) == 0;
}

/// <summary>An axis or a hat (HIDP_VALUE_CAPS).</summary>
[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct HidValue
{
    [FieldOffset(0)] public ushort Page;
    [FieldOffset(2)] public byte Report;
    [FieldOffset(6)] public ushort Link;
    [FieldOffset(18)] public ushort Bits;
    [FieldOffset(40)] public int Min;
    [FieldOffset(44)] public int Max;
    [FieldOffset(56)] public ushort Usage;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PendingRead { public nuint Status, Bytes; public ulong Offset; public nint Event; }

/// <summary>A device came or went (DEV_BROADCAST_DEVICEINTERFACE). The name goes on behind the structure.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DeviceNotice
{
    public const uint Interface = 5;
    public uint Size, Kind, Reserved;
    public Guid Class;
    public char Name;
}

/// <summary>Everything the input part asks of Windows. Kept apart from the other native calls because nobody else needs it.</summary>
internal static unsafe partial class InputApi
{
    /// <summary>Marks what we send ourselves, so that it never comes back as input.</summary>
    public const nuint Ours = 0x57535231;

    public static readonly Guid HidClass = new(0x4D1E55B2, 0xF16F, 0x11CF, 0x88, 0xCB, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30);

    // ---- hooks, raw input, hotkeys, notices ----

    [LibraryImport("user32", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    public static partial nint SetWindowsHookEx(int kind, delegate* unmanaged<int, nuint, void*, nint> callback, nint module, uint thread);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32")]
    public static partial nint CallNextHookEx(nint hook, int code, nuint message, void* hit);

    [LibraryImport("user32", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostThreadMessage(uint thread, uint message, nuint w, nint l);

    [LibraryImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterRawInputDevices(RawDevice* devices, uint count, uint size);

    [LibraryImport("user32")]
    public static partial uint GetRawInputData(nint input, uint command, void* data, ref uint size, uint headerSize);

    [LibraryImport("user32")]
    public static partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> callback, uint process, uint thread, uint flags);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWinEvent(nint hook);

    [LibraryImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint window, int id);

    // ---- sending ----

    [LibraryImport("user32", SetLastError = true)]
    public static partial uint SendInput(uint count, SentInput* inputs, int size);

    [LibraryImport("user32", EntryPoint = "MapVirtualKeyExW")]
    public static partial uint MapVirtualKeyEx(uint key, uint kind, nint layout);

    [LibraryImport("user32")]
    public static partial nint GetKeyboardLayout(uint thread);

    [LibraryImport("user32")]
    public static partial uint GetWindowThreadProcessId(nint window, out uint process);

    // ---- controllers ----

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    public static partial int GetInterfaceListSize(out uint length, in Guid kind, nint device, uint flags);

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Get_Device_Interface_ListW")]
    public static partial int GetInterfaceList(in Guid kind, nint device, char* list, uint length, uint flags);

    [LibraryImport("user32", EntryPoint = "RegisterDeviceNotificationW")]
    public static partial nint RegisterDeviceNotification(nint window, DeviceNotice* filter, uint flags);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterDeviceNotification(nint registration);

    [LibraryImport("hid", EntryPoint = "HidD_GetAttributes")]
    public static partial byte GetAttributes(nint device, ref HidAttributes attributes);

    [LibraryImport("hid", EntryPoint = "HidD_GetPreparsedData")]
    public static partial byte GetDescription(nint device, out nint description);

    [LibraryImport("hid", EntryPoint = "HidD_FreePreparsedData")]
    public static partial byte FreeDescription(nint description);

    [LibraryImport("hid", EntryPoint = "HidD_SetNumInputBuffers")]
    public static partial byte SetQueueLength(nint device, uint reports);

    [LibraryImport("hid", EntryPoint = "HidD_GetProductString")]
    public static partial byte GetProductName(nint device, char* text, uint bytes);

    [LibraryImport("hid", EntryPoint = "HidD_GetSerialNumberString")]
    public static partial byte GetSerialNumber(nint device, char* text, uint bytes);

    [LibraryImport("hid", EntryPoint = "HidP_GetCaps")]
    public static partial int GetCaps(nint description, out HidCaps caps);

    [LibraryImport("hid", EntryPoint = "HidP_GetButtonCaps")]
    public static partial int GetButtonCaps(int reportKind, HidButtons* caps, ref ushort count, nint description);

    [LibraryImport("hid", EntryPoint = "HidP_GetValueCaps")]
    public static partial int GetValueCaps(int reportKind, HidValue* caps, ref ushort count, nint description);

    [LibraryImport("hid", EntryPoint = "HidP_InitializeReportForID")]
    public static partial int EmptyReport(int reportKind, byte report, nint description, byte* bytes, uint length);

    [LibraryImport("hid", EntryPoint = "HidP_SetUsages")]
    public static partial int SetButtons(int reportKind, ushort page, ushort link, ushort* usages, ref uint count, nint description, byte* bytes, uint length);

    /// <param name="count">In: room for so many numbers. Out: how many buttons are pressed.</param>
    [LibraryImport("hid", EntryPoint = "HidP_GetUsages")]
    public static partial int GetButtons(int reportKind, ushort page, ushort link, ushort* usages, ref uint count, nint description, byte* bytes, uint length);

    [LibraryImport("hid", EntryPoint = "HidP_SetUsageValue")]
    public static partial int SetValue(int reportKind, ushort page, ushort link, ushort usage, uint value, nint description, byte* bytes, uint length);

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFile(nint file, byte* buffer, uint bytes, nint read, PendingRead* overlapped);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetOverlappedResult(nint file, PendingRead* overlapped, out uint bytes, int wait);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CancelIoEx(nint file, PendingRead* overlapped);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    // ---- waiting ----

    [LibraryImport("kernel32", EntryPoint = "CreateEventW")]
    public static partial nint CreateEvent(nint security, int manual, int set, nint name);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetEvent(nint handle);

    [LibraryImport("kernel32")]
    public static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32", EntryPoint = "GetExitCodeProcess")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetExitCode(nint process, out uint code);

    [LibraryImport("kernel32", EntryPoint = "CreateWaitableTimerExW")]
    public static partial nint CreateTimer(nint security, nint name, uint flags, uint access);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, int wakePc);

    [LibraryImport("kernel32")]
    public static partial uint GetCurrentThreadId();

    // ---- the program in front ----

    [LibraryImport("kernel32", SetLastError = true)]
    public static partial nint OpenProcess(uint access, int inherit, uint process);

    [LibraryImport("kernel32", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryImageName(nint process, uint flags, char* path, ref uint length);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetTokenInformation(nint token, int what, void* data, uint size, out uint needed);
}
