using System.ComponentModel;
using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Sound;
using Wsr.Core.Buttons;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ears;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>When the free ears wake up and when they sleep, and the helper as a real program.</summary>
public sealed class EarsServiceTests : WithFolder
{
    private readonly FakeTime _clock = new();
    private readonly AppSettings _settings = new();
    private bool _session, _listensHere = true;
    private int _starts;
    private ulong _free = 8UL << 30;
    private Func<IEarsHelper> _start = () => new Quiet();
    private readonly EarsService _service;

    public EarsServiceTests()
    {
        _settings.Buttons.Always.Add(new Mapping { Input = "Key:F9", Action = new() { Kind = ActionKind.App, Command = "talk" } });
        _service = new EarsService(new EarsSurroundings { GameRuns = () => _session, HasSession = () => _session, InUse = () => _listensHere, FreeMemory = () => _free }, new EarsStore(new FakeWeb(), _folder, [], _clock), _ =>
        {
            Interlocked.Increment(ref _starts);
            return _start();
        }, _clock);
    }

    /// <summary>The app looks once per second. An hour passes in no time here, so a helper that was just started gets as long as it needs.</summary>
    private void Pass(double seconds)
    {
        _service.Apply(_settings.Copy());
        for (var i = 0; i < seconds; i++)
        {
            _service.Check();
            Assert.True(SpinWait.SpinUntil(() => _clock.Running == 0, 10_000));
            _clock.Advance(1);
        }
    }

    [Fact]
    public void They_wake_up_beside_a_session_and_sleep_some_minutes_later()
    {
        Pass(30);
        Assert.False(_service.Local.IsAwake);
        _session = true;
        Pass(2);
        Assert.True(_service.Local.IsAwake);
        Pass(3600);
        Assert.True(_service.Local.IsAwake);
        _session = false;
        Pass(4 * 60);
        Assert.True(_service.Local.IsAwake);
        Pass(2 * 60);
        Assert.Equal((false, 1), (_service.Local.IsAwake, _starts));
    }

    /// <summary>The page says of the engineer that is switched off: no cost.</summary>
    [Fact]
    public void With_the_engineer_they_go_at_once()
    {
        _session = true;
        Pass(2);
        Assert.True(_service.Local.IsAwake);
        (_settings.Engineer.On, _listensHere) = (false, false);
        _service.Apply(_settings.Copy());
        Assert.False(_service.Local.IsAwake);
        // And when he comes back, they come with him.
        (_settings.Engineer.On, _listensHere) = (true, true);
        Pass(62);
        Assert.Equal((true, 2), (_service.Local.IsAwake, _starts));
    }

    /// <summary>He got them with an earlier version, and nothing that he has is taken away before he wants it.</summary>
    [Fact]
    public void The_former_ears_go_on_hearing_him_until_he_removes_them()
    {
        // None of the better ones is here.
        var better = new EarsStore(new FakeWeb(), Path.Combine(_folder, "better"), EarsParts.All, _clock);
        var former = new EarsStore(new FakeWeb(), Path.Combine(_folder, "former"), [], _clock);
        List<string> folders = [];
        using var service = new EarsService(new EarsSurroundings { GameRuns = () => true, HasSession = () => true, InUse = () => true, FreeMemory = () => _free }, better, folder =>
        {
            folders.Add(Path.GetFileName(folder));
            return new Quiet();
        }, _clock, former);
        IEarsDesk desk = service;
        service.Apply(_settings);
        service.Check();
        Assert.Equal((true, true, EarsStep.Missing), (service.Local.IsAwake, desk.HasFormer, desk.State.Step));
        Assert.True(SpinWait.SpinUntil(() => folders.Count > 0, 10_000));
        Assert.Equal(["former"], folders);
        desk.RemoveFormer();
        service.Check();
        Assert.Equal((false, false), (service.Local.IsAwake, desk.HasFormer));
    }

    [Fact]
    public void What_is_left_of_a_download_of_the_former_ears_does_not_stay_for_ever()
    {
        var place = Path.Combine(_folder, "former");
        Directory.CreateDirectory(place);
        File.WriteAllText(Path.Combine(place, "encoder.int8.onnx.part"), "half of it");
        var former = new EarsStore(new FakeWeb(), place, EarsParts.Former, _clock);
        using var service = new EarsService(new EarsSurroundings { GameRuns = () => false, HasSession = () => false, InUse = () => true }, new EarsStore(new FakeWeb(), _folder, [], _clock), _ => new Quiet(), _clock, former);
        Assert.True(SpinWait.SpinUntil(() => !Directory.Exists(place), 10_000));
        Assert.False(((IEarsDesk)service).HasFormer);
    }

    [Fact]
    public void Nobody_wakes_them_when_somebody_else_listens_or_no_button_asks_them()
    {
        (_session, _listensHere) = (true, false);
        Pass(10);
        Assert.False(_service.Local.IsAwake);
        (_listensHere, _settings.Buttons.Always) = (true, []);
        Pass(10);
        Assert.Equal((false, 0), (_service.Local.IsAwake, _starts));
    }

    [Fact]
    public void His_limit_for_memory_counts_for_them_too()
    {
        (_session, _settings.Limits.MaxMemoryMb) = (true, 512);
        Pass(5);
        Assert.Equal((false, Health.Attention), (_service.Local.IsAwake, _service.State.Health));
        Assert.Contains("your limit on the page General is 512 MB", _service.State.Text, StringComparison.Ordinal);
        _settings.Limits.MaxMemoryMb = 2048;
        Pass(2);
        Assert.Equal((true, ""), (_service.Local.IsAwake, _service.State.Text));
        _settings.Limits.MaxMemoryMb = 512;
        Pass(2);
        Assert.False(_service.Local.IsAwake);
    }

    /// <summary>16 GB, and a game that takes 13 of them: measured, a question then costs the game seconds, because all of the helper's memory comes back from the drive.</summary>
    [Fact]
    public void When_the_game_needs_the_memory_they_give_theirs_back_and_he_sees_why()
    {
        const ulong mb = 1 << 20;
        (_session, _free) = (true, 1400 * mb);
        Pass(5);
        Assert.Equal((false, 0), (_service.Local.IsAwake, _starts));
        Assert.Contains("the game comes first", _service.State.Text, StringComparison.Ordinal);
        _free = 2500 * mb;
        Pass(2);
        Assert.Equal((true, ""), (_service.Local.IsAwake, _service.State.Text));
        // What they have taken themselves does not send them away.
        _free = 1000 * mb;
        Pass(120);
        Assert.Equal((true, 1), (_service.Local.IsAwake, _starts));
        _free = 500 * mb;
        Pass(1);
        Assert.False(_service.Local.IsAwake);
        // What they have given back is not enough for them to come again.
        _free = 1300 * mb;
        Pass(600);
        Assert.Equal((false, 1, Health.Attention), (_service.Local.IsAwake, _starts, _service.State.Health));
        _free = 4000 * mb;
        Pass(2);
        Assert.True(_service.Local.IsAwake);
    }

    [Fact]
    public void A_helper_that_does_not_come_up_is_tried_less_and_less_and_he_sees_why()
    {
        (_session, _start) = (true, () => throw new Win32Exception(5));
        Pass(1800);
        // At once, and then after two, four and eight minutes more.
        Assert.Equal(4, _starts);
        Assert.Equal((Health.Attention, "Windows does not let his free ears start. A virus scanner may be the reason."), (_service.State.Health, _service.State.Text));
    }

    /// <summary>The real program with the real line between both, as far as it goes without 700 MB of files.</summary>
    [Fact]
    public void The_helper_of_the_real_program_says_that_its_files_are_not_right_and_ends()
    {
        using var helper = new EarsProcess(_folder, Path.Combine(AppContext.BaseDirectory, "wesimracers.exe"));
        Assert.Equal(EarsLine.Damaged, EarsLine.Read(helper.Output)!.Value.Kind);
        Assert.Null(EarsLine.Read(helper.Output));
        // Whoever still talks to it notices that, and putting it away is no trouble.
        Assert.ThrowsAny<IOException>(() => EarsLine.Write(helper.Input, EarsLine.Sound, new byte[100_000]));
    }

    /// <summary>A helper that finds something wrong in its first moment may be gone before it is put into the box. What it has said is still there to be read.</summary>
    [Fact]
    public void Whoever_is_gone_already_needs_no_box()
    {
        using var program = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 3") { UseShellExecute = false, CreateNoWindow = true })!;
        program.WaitForExit();
        using var box = new Job(Job.Idle);
        box.Add(program.Handle);
        Assert.Equal(3, program.ExitCode);
        Assert.Throws<Win32Exception>(() => box.Add(0));
    }

    [Fact]
    public void What_lies_in_the_box_works_behind_everybody_else_until_it_may_come_forward()
    {
        using var program = Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
        using (var box = new Job(Job.Idle))
        {
            box.Add(program.Handle);
            Assert.Equal(ProcessPriorityClass.Idle, program.PriorityClass);
            Assert.True(box.Rank(Job.BelowNormal));
            program.Refresh();
            Assert.Equal(ProcessPriorityClass.BelowNormal, program.PriorityClass);
        }
        Assert.True(program.WaitForExit(10_000));
    }

    [Fact]
    public void What_the_helper_costs_is_shown_as_ours()
    {
        var usage = new Usage(() => (TimeSpan.FromSeconds(3), 940));
        usage.Measure(new LimitSettings(), catchesUp: false, drives: false);
        Assert.Equal(940, usage.HelperMb);
        Assert.InRange(usage.MemoryMb, 945, 2000);
    }

    /// <summary>It is there and has nothing to say.</summary>
    private sealed class Quiet : IEarsHelper
    {
        public Stream Input => Stream.Null;
        public Stream Output { get; } = new MemoryStream([EarsLine.Ready, 0, 0, 0, 0]);
        public (TimeSpan, float) Cost => default;

        public void Hurry(bool on)
        {
        }

        public void Dispose()
        {
        }
    }
}
