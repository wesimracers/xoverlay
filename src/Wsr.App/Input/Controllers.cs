using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Util;

namespace Wsr.App.Input;

/// <summary>
/// All wheels, boxes and gamepads. Windows tells when one is plugged in or pulled out; nothing is ever searched for again
/// and again. A controller that drops out does not concern the others. Belongs to the input thread.
/// </summary>
internal sealed unsafe class Controllers : IDisposable
{
    /// <summary>A freshly plugged device may need a moment before it can be opened.</summary>
    private static readonly double[] Tries = [0, 0.1, 0.3, 1, 3];
    private const string ClassName = "wesimracers.controllers";
    private static Controllers? _instance;
    private readonly Queue<(string Path, bool Arrived)> _notices = new();
    private readonly List<Controller> _present = [];
    private readonly List<(string Path, int Try, double At)> _expected = [];
    private readonly Action<Controller, int, InputChange> _changed;
    private readonly nint _window, _notification;
    private Func<Controller, bool> _wanted = _ => false;

    /// <param name="changed">A button of a controller went down or up.</param>
    public Controllers(Action<Controller, int, InputChange> changed)
    {
        const int onlyMessages = -3;
        (_instance, _changed) = (this, changed);
        fixed (char* name = ClassName)
        {
            var type = new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = &Handler, Instance = Kernel32.GetModuleHandle(0), ClassName = name };
            User32.RegisterClassEx(type);
        }
        _window = User32.CreateWindowEx(0, ClassName, "", 0, 0, 0, 0, 0, onlyMessages, 0, Kernel32.GetModuleHandle(0), 0);
        // First ask to be told, then look what is there: so nothing can slip in between.
        var filter = new DeviceNotice { Size = (uint)sizeof(DeviceNotice), Kind = DeviceNotice.Interface, Class = InputApi.HidClass };
        _notification = InputApi.RegisterDeviceNotification(_window, &filter, 0);
        if (_notification == 0) Log.Warn("Windows does not tell when controllers are plugged in");
        foreach (var path in All()) Expect(path, 0);
    }

    public IReadOnlyList<Controller> Present => _present;

    /// <summary>Somebody came or went since the last call of <see cref="Step"/>.</summary>
    public event Action<Controller, bool>? Moved;

    /// <summary>When <see cref="Step"/> wants to be called although no event is set.</summary>
    public double NextDue(double now)
    {
        var next = double.PositiveInfinity;
        foreach (var (_, _, at) in _expected) next = Math.Min(next, at);
        foreach (var controller in _present)
            if (controller.IsOpen && controller.RestsUntil > now) next = Math.Min(next, controller.RestsUntil);
        return next;
    }

    /// <summary>Listens to these and to no others.</summary>
    public void Listen(Func<Controller, bool> wanted, double now)
    {
        _wanted = wanted;
        foreach (var controller in _present)
        {
            if (controller.IsOpen && !wanted(controller)) controller.Dispose();
            else if (!controller.IsOpen && !controller.Refused && wanted(controller)) controller.Open(now);
        }
    }

    public int AddEvents(nint* handles, int count, int most, double now)
    {
        foreach (var controller in _present)
            if (controller.IsOpen && controller.RestsUntil <= now && count < most) handles[count++] = controller.News;
        return count;
    }

    public void Step(double now)
    {
        while (_notices.TryDequeue(out var notice))
        {
            _expected.RemoveAll(one => one.Path == notice.Path);
            if (notice.Arrived) Expect(notice.Path, now);
            else if (_present.Find(controller => controller.Info.Path == notice.Path) is { } gone) Remove(gone);
        }
        for (var i = _expected.Count - 1; i >= 0; i--)
        {
            var (path, attempt, at) = _expected[i];
            if (at > now) continue;
            _expected.RemoveAt(i);
            if (Controller.Examine(path, out var answers) is { } controller) Add(controller, attempt, now);
            else if (!answers) TryAgain(path, attempt, now);
        }
        for (var i = _present.Count - 1; i >= 0; i--)
        {
            var controller = _present[i];
            if (!controller.IsOpen || controller.Read(now, _changed)) continue;
            Remove(controller);
            TryAgain(controller.Info.Path, controller.Attempt, now);
        }
    }

    private void TryAgain(string path, int attempt, double now)
    {
        if (++attempt < Tries.Length) _expected.Add((path, attempt, now + Tries[attempt]));
    }

    private void Expect(string path, double now)
    {
        if (!_present.Exists(controller => controller.Info.Path == path)) _expected.Add((path, 0, now));
    }

    private void Add(Controller controller, int attempt, double now)
    {
        controller.Attempt = attempt;
        _present.Add(controller);
        Moved?.Invoke(controller, true);
        if (_wanted(controller) && !controller.IsOpen) controller.Open(now);
    }

    private void Remove(Controller controller)
    {
        _present.Remove(controller);
        controller.Dispose();
        Moved?.Invoke(controller, false);
    }

    /// <summary>The addresses of all HID devices, keyboards and mice included. Small letters everywhere: Windows writes the same address in different ways.</summary>
    private static string[] All()
    {
        // While Windows starts, devices come so quickly that the list can outgrow its size between the two questions.
        const int tooSmall = 26, mostTries = 10;
        var answer = tooSmall;
        for (var tries = 0; answer == tooSmall && tries < mostTries; tries++)
        {
            if (InputApi.GetInterfaceListSize(out var length, InputApi.HidClass, 0, 0) != 0) break;
            var list = new char[length + 1];
            fixed (char* first = list) answer = InputApi.GetInterfaceList(InputApi.HidClass, 0, first, length, 0);
            if (answer == 0) return new string(list).ToLowerInvariant().Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        return [];
    }

    /// <summary>Windows calls it while the input thread reads its messages: only notes what happened.</summary>
    [UnmanagedCallersOnly]
    private static nint Handler(nint window, uint message, nuint w, nint l)
    {
        const uint deviceChange = 0x219;
        const nuint arrived = 0x8000, removed = 0x8004;
        if (message == deviceChange && (w is arrived or removed) && l != 0 && ((DeviceNotice*)l)->Kind == DeviceNotice.Interface)
            _instance?._notices.Enqueue((new string(&((DeviceNotice*)l)->Name).ToLowerInvariant(), w == arrived));
        return User32.DefWindowProc(window, message, w, l);
    }

    public void Dispose()
    {
        if (_instance == this) _instance = null;
        if (_notification != 0) InputApi.UnregisterDeviceNotification(_notification);
        User32.DestroyWindow(_window);
        foreach (var controller in _present) controller.Dispose();
    }
}
