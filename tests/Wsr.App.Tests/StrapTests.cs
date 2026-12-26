using Wsr.App.Native;
using Wsr.App.Pulse;
using Wsr.Core.Pulse;
using Xunit.Abstractions;

namespace Wsr.App.Tests;

public sealed class StrapTests(ITestOutputHelper output)
{
    /// <summary>The first two stand in the headers of Windows, the others came out of Microsoft's own generator for .NET.</summary>
    [Fact]
    public void Ids_of_what_is_made_for_certain_classes_follow_the_rule_of_Microsoft()
    {
        Assert.Equal(new Guid("cdb5efb3-5788-509d-9be1-71ccb8a3362a"), WinRt.IdOf("pinterface({9fc2b0bb-e446-44e2-aa61-9cab8f636af2};b1)"));
        Assert.Equal(new Guid("2f13c006-a03a-5f69-b090-75a43e33423e"), WinRt.IdOf("pinterface({bbe1fa4c-b0e3-4583-baef-1f1b2e483e56};string)"));
        Assert.Equal(new Guid("90eb4eca-d465-5ea0-a61c-033c8c5ecef2"), WindowsStraps.ReceivedHandler);
        Assert.Equal(new Guid("c1f420f6-6292-5760-a2c9-9ddf98683cfc"), WindowsStraps.ChangedHandler);
    }

    /// <summary>Windows still calls a handler at the moment when it is taken away, and lets go of it later than we do.</summary>
    [Fact]
    public unsafe void A_handler_answers_for_its_kind_and_is_silent_after_its_end()
    {
        var calls = new List<(nint, nint)>();
        var handler = new WinRtHandler(WindowsStraps.ChangedHandler, (sender, happened) =>
        {
            calls.Add((sender, happened));
            if (sender == 3) throw new InvalidOperationException("A fault of ours must not leave the handler.");
        });
        var held = Com.Query(handler.Pointer, WindowsStraps.ChangedHandler);
        Assert.ThrowsAny<Exception>(() => Com.Query(held, WindowsStraps.ReceivedHandler));
        Assert.Equal((0, 0), (Call(held, 1, 2), Call(held, 3, 4)));
        handler.Dispose();
        Assert.Equal(0, Call(held, 5, 6));
        Assert.Equal([(1, 2), (3, 4)], calls);
        Com.Release(ref held);

        static int Call(nint handler, nint sender, nint happened) => ((delegate* unmanaged<nint, nint, nint, int>)Com.Method(handler, 3))(handler, sender, happened);
    }

    /// <summary>Most machines that build this have no Bluetooth. Whatever they have, it is an answer and no crash, and nothing is left running.</summary>
    [Fact]
    public async Task Bluetooth_answers_or_says_that_it_is_not_there()
    {
        var straps = new WindowsStraps();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var state = await straps.StateAsync(stop.Token);
        output.WriteLine($"{state}");
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var error = await Record.ExceptionAsync(() => straps.SearchAsync(thorough: true, (_, _) => { }, soon.Token));
        output.WriteLine($"{error?.Message}");
        Assert.True(error is StrapException or OperationCanceledException, $"{error}");
        if (state != BluetoothState.On) return;
        error = await Record.ExceptionAsync(() => straps.ListenAsync(new Strap(0xC1_02_03_04_05_06, IsRandom: true, "nobody"), () => { }, _ => { }, stop.Token));
        output.WriteLine($"{error?.Message}");
        Assert.True(error is StrapException or OperationCanceledException, $"{error}");
    }
}
