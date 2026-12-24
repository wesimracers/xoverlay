using System.Runtime.InteropServices;
using Wsr.Core.Buttons;
using Wsr.Core.Util;

namespace Wsr.App.Input;

/// <summary>
/// One wheel, button box or gamepad. Its reports are read straight from Windows' HID layer: nothing is taken away from the
/// game, force feedback is not touched, and no other device is asked. Windows keeps a queue of reports for us, so a short
/// pulse of a knob is never missed, however late we look.
/// </summary>
internal sealed unsafe class Controller : IDisposable
{
    /// <summary>A wheel sends up to a thousand reports a second. When they come faster than this, they are collected for a moment instead of waking us for each.</summary>
    private const double BusySeconds = 0.005, RestSeconds = 0.004;
    /// <summary>Within this time after the start a controller has told its state, if it does that at all.</summary>
    private const double FirstReportSeconds = 0.6;
    private const int ReportsPerRead = 64;
    private const ushort Desktop = 1, ButtonPage = 9, Hat = 0x39;
    private const int Ok = 0x00110000, InputReports = 0;
    private readonly ControllerReports _reports = new();
    private readonly List<(int, InputChange)> _changes = [];
    private readonly int _reportBytes;
    private nint _file = -1;
    private PendingRead* _pending;
    private byte* _buffer;
    private bool _reading;
    private double _lastData, _openedAt;

    private Controller(FoundDevice info, int reportBytes) => (Info, _reportBytes) = (info, reportBytes);

    public FoundDevice Info { get; }

    /// <summary>The name of this controller in mappings: <see cref="InputDevice.Id"/>.</summary>
    public string Id { get; set; } = "";

    public bool IsOpen => _file != -1;

    /// <summary>Windows did not let us listen. Asked once, until it is plugged in again.</summary>
    public bool Refused { get; private set; }

    /// <summary>The moment from which its event may wake us again.</summary>
    public double RestsUntil { get; private set; }

    /// <summary>Set when there is a new report.</summary>
    public nint News => _pending->Event;

    /// <summary>Null when this is no controller with buttons: keyboards, mice and pedals are HID devices too.</summary>
    /// <param name="answers">False when it cannot be asked yet.</param>
    public static Controller? Examine(string path, out bool answers)
    {
        // Without any access rights: asking for ids and names disturbs nobody.
        var file = Open(path, access: 0, flags: 0);
        answers = file != -1;
        if (!answers) return null;
        nint description = 0;
        try
        {
            var ids = new HidAttributes { Size = (uint)sizeof(HidAttributes) };
            if (InputApi.GetDescription(file, out description) == 0 || InputApi.GetCaps(description, out var caps) != Ok || InputApi.GetAttributes(file, ref ids) == 0) return null;
            const ushort joystick = 4, gamepad = 5, multiAxis = 8;
            if (caps.Page != Desktop || caps.Usage is not (joystick or gamepad or multiAxis) || caps.InputBytes == 0 || caps.ButtonCaps == 0) return null;
            return new Controller(new FoundDevice(path, ids.Vendor, ids.Product, Text(file, &InputApi.GetSerialNumber), Text(file, &InputApi.GetProductName)), caps.InputBytes);
        }
        finally
        {
            if (description != 0) InputApi.FreeDescription(description);
            InputApi.CloseHandle(file);
        }
    }

    private static nint Open(string path, uint access, uint flags)
    {
        const uint shareReadAndWrite = 3, existing = 3;
        return InputApi.CreateFile(path, access, shareReadAndWrite, 0, existing, flags, 0);
    }

    private static string Text(nint file, delegate*<nint, char*, uint, byte> read)
    {
        const int most = 126;
        var text = stackalloc char[most + 1];
        return read(file, text, most * sizeof(char)) != 0 ? new string(text).Trim() : "";
    }

    /// <summary>Starts listening.</summary>
    public void Open(double now)
    {
        const uint read = 0x80000000, overlapped = 0x40000000, longestQueue = 512;
        _file = Open(Info.Path, read, overlapped);
        Refused = _file == -1;
        if (Refused)
        {
            Log.Warn($"controller {Info.Vendor:X4}:{Info.Product:X4} could not be opened: {Marshal.GetLastPInvokeError()}");
            return;
        }
        if (_reports.Count == 0) LearnLayout();
        _reports.Forget();
        InputApi.SetQueueLength(_file, longestQueue);
        _pending = (PendingRead*)NativeMemory.AllocZeroed((nuint)sizeof(PendingRead));
        _pending->Event = InputApi.CreateEvent(0, manual: 1, set: 0, 0);
        _buffer = (byte*)NativeMemory.Alloc((nuint)(_reportBytes * ReportsPerRead));
        _openedAt = now;
        // Nobody would wake us for a read that was never started.
        if (!Ask()) InputApi.SetEvent(_pending->Event);
    }

    /// <summary>Tells Windows where to put the next reports. False when the controller is gone.</summary>
    private bool Ask()
    {
        const int reportsWaiting = 997;
        return _reading = InputApi.ReadFile(_file, _buffer, (uint)(_reportBytes * ReportsPerRead), 0, _pending) || Marshal.GetLastPInvokeError() == reportsWaiting;
    }

    /// <summary>
    /// Finds out which bit of a report is which button: takes an empty report, presses one button in it and looks which bit
    /// has changed. After that no question to Windows is needed for a report.
    /// </summary>
    private void LearnLayout()
    {
        if (InputApi.GetDescription(_file, out var description) == 0) return;
        try
        {
            if (InputApi.GetCaps(description, out var caps) != Ok) return;
            var buttons = new HidButtons[caps.ButtonCaps];
            var count = caps.ButtonCaps;
            fixed (HidButtons* first = buttons)
                if (count > 0 && InputApi.GetButtonCaps(InputReports, first, ref count, description) == Ok)
                    foreach (var group in buttons.AsSpan(0, count))
                        for (var number = group.First; group.Page == ButtonPage && number <= (group.IsRange != 0 ? group.Last : group.First) && number <= InputId.MostButtons; number++)
                            if (BitOf(description, group.Report, group.Page, group.Link, number, isButton: true) is >= 0 and var bit) _reports.AddButton(group.Report, _reportBytes, bit, number);
            var values = new HidValue[caps.ValueCaps];
            count = caps.ValueCaps;
            var hats = 0;
            fixed (HidValue* first = values)
                if (count > 0 && InputApi.GetValueCaps(InputReports, first, ref count, description) == Ok)
                    foreach (var value in values.AsSpan(0, count))
                        if (value is { Page: Desktop, Usage: Hat } && BitOf(description, value.Report, value.Page, value.Link, value.Usage, isButton: false) is >= 0 and var bit) _reports.AddHat(value.Report, _reportBytes, bit, value.Bits, value.Min, value.Max, hats++);
        }
        finally
        {
            InputApi.FreeDescription(description);
        }
    }

    /// <summary>-1 when it cannot be found out.</summary>
    private int BitOf(nint description, byte report, ushort page, ushort link, ushort usage, bool isButton)
    {
        var length = (uint)_reportBytes;
        byte* off = stackalloc byte[_reportBytes], on = stackalloc byte[_reportBytes];
        if (InputApi.EmptyReport(InputReports, report, description, off, length) != Ok || InputApi.EmptyReport(InputReports, report, description, on, length) != Ok) return -1;
        uint one = 1;
        if (isButton ? InputApi.SetButtons(InputReports, page, link, &usage, ref one, description, on, length) != Ok
            : InputApi.SetValue(InputReports, page, link, usage, 0, description, off, length) != Ok || InputApi.SetValue(InputReports, page, link, usage, 1, description, on, length) != Ok) return -1;
        for (var bit = 0; bit < _reportBytes * 8; bit++)
            if (((off[bit / 8] ^ on[bit / 8]) >> (bit % 8) & 1) != 0) return bit;
        return -1;
    }

    /// <summary>Takes in everything that has arrived. False when the controller is gone.</summary>
    public bool Read(double now, Action<Controller, int, InputChange> changed)
    {
        const int stillWaiting = 0x103;
        if (now < RestsUntil) return true;
        while (true)
        {
            if (!_reading && !Ask()) return false;
            if (Volatile.Read(ref _pending->Status) == stillWaiting) return true;
            _reading = false;
            if (!InputApi.GetOverlappedResult(_file, _pending, out var bytes, wait: 0)) return false;
            for (var at = 0; at + _reportBytes <= bytes; at += _reportBytes) _reports.Read(new ReadOnlySpan<byte>(_buffer + at, _reportBytes), late: now - _openedAt > FirstReportSeconds, _changes);
            foreach (var (code, change) in _changes) changed(this, code, change);
            _changes.Clear();
            if (now - _lastData < BusySeconds) RestsUntil = now + RestSeconds;
            _lastData = now;
        }
    }

    public void Dispose()
    {
        if (_file == -1) return;
        // Windows may still be writing into the buffer, so the memory can only go when the last read has ended. A driver
        // that does not answer keeps those few kilobytes; waiting for it would stop all other buttons.
        const uint shortWhile = 100;
        if (_reading) InputApi.CancelIoEx(_file, _pending);
        var ended = !_reading || InputApi.WaitForSingleObject(_pending->Event, shortWhile) == 0;
        InputApi.CloseHandle(_file);
        if (ended)
        {
            InputApi.CloseHandle(_pending->Event);
            NativeMemory.Free(_pending);
            NativeMemory.Free(_buffer);
        }
        (_file, _reading, RestsUntil) = (-1, false, 0);
    }
}
