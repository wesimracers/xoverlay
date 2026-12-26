using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>Settings for the next stop: proposed by him, sent by the driver, and "set" only when the game shows it.</summary>
public sealed class TalkPitDeskTests : IDisposable
{
    private static readonly PitProposal Fuel = new(new PitOrder(62, null, null), new FactSheet(new(true, true), true)), Tyres = new(new PitOrder(null, PitService.AllTyres, 0), new FactSheet(new(true, true), true));
    private readonly Game _game = new();
    private readonly RaceState _race = new(NoKnowledge.Instance);
    private readonly PitDesk _desk;
    private readonly List<PitDeskState> _changes = [];
    private double _now = 100;

    public TalkPitDeskTests()
    {
        _desk = new PitDesk(_game, () => _now);
        _desk.Changed += () => _changes.Add(_desk.State);
        _desk.Watch(_race);
    }

    public void Dispose() => _desk.Dispose();

    /// <summary>"Press confirm", he said, and there was no such button.</summary>
    [Fact]
    public void Whoever_has_no_button_to_agree_with_is_not_asked()
    {
        var hasButton = false;
        using var desk = new PitDesk(_game, () => _now, () => hasButton);
        desk.Propose(Fuel);
        Assert.Equal((false, PitDeskState.Nothing), (desk.Supported, desk.State));
        hasButton = true;
        desk.Propose(Fuel);
        Assert.Equal((true, PitDeskState.Waiting), (desk.Supported, desk.State));
    }

    [Fact]
    public void Nothing_is_sent_before_the_driver_has_agreed_and_it_is_set_only_when_the_game_shows_it()
    {
        _desk.Propose(Fuel);
        Assert.Equal((PitDeskState.Waiting, 0), (_desk.State, _game.Orders.Count));
        _desk.Confirm();
        // The finger was quicker than the game.
        _desk.Confirm();
        Assert.Equal((PitDeskState.Sent, 1), (_desk.State, _game.Orders.Count));
        // On its way into the game it cannot be changed or taken back any more.
        _desk.Propose(Tyres);
        _desk.Dismiss();
        Assert.Equal((PitDeskState.Sent, Fuel), (_desk.State, _desk.Proposal));
        _game.Answer(PitOrderResult.Done);
        Assert.Equal([PitDeskState.Waiting, PitDeskState.Sent, PitDeskState.Set], _changes);
        Assert.Same(Fuel.Order, _game.Orders.Single());
    }

    [Theory]
    [InlineData(PitOrderResult.NotAccepted)]
    [InlineData(PitOrderResult.NotNow)]
    [InlineData(PitOrderResult.NotSupported)]
    [InlineData(null)]
    public void A_game_that_refuses_is_told_honestly(PitOrderResult? answer)
    {
        _desk.Propose(Fuel);
        _desk.Confirm();
        _game.Answer(answer);
        Assert.Equal(PitDeskState.Failed, _desk.State);
        // He can try once more.
        _desk.Propose(Fuel);
        _desk.Confirm();
        Assert.Equal((PitDeskState.Sent, 2), (_desk.State, _game.Orders.Count));
    }

    [Fact]
    public void A_proposal_that_nobody_answers_goes_away_and_a_result_after_a_moment()
    {
        _desk.Propose(Fuel);
        _now += 119;
        _desk.Watch(_race);
        Assert.Equal(PitDeskState.Waiting, _desk.State);
        // The same once more does not make it younger, another one does.
        _desk.Propose(Fuel with { });
        _now += 2;
        _desk.Watch(_race);
        Assert.Equal(PitDeskState.Nothing, _desk.State);

        _desk.Propose(Tyres);
        _desk.Confirm();
        _game.Answer(PitOrderResult.Done);
        _now += 9;
        _desk.Watch(_race);
        Assert.Equal(PitDeskState.Set, _desk.State);
        _now += 2;
        _desk.Watch(_race);
        Assert.Equal((PitDeskState.Nothing, null), (_desk.State, _desk.Proposal));
        _desk.Confirm();
        Assert.Single(_game.Orders);
    }

    [Fact]
    public void In_the_box_of_a_race_it_is_too_late_and_no_is_no()
    {
        _desk.Propose(Fuel);
        _race.Frame.Player.InPitStall = true;
        // In practice he may stand there and think about it.
        _desk.Watch(_race);
        Assert.Equal(PitDeskState.Waiting, _desk.State);
        Planted.Set(_race.Session, nameof(SessionTracker.Kind), SessionKind.Race);
        _desk.Watch(_race);
        Assert.Equal(PitDeskState.Nothing, _desk.State);
        _desk.Propose(Tyres);
        _desk.Dismiss();
        _desk.Confirm();
        Assert.Empty(_game.Orders);
    }

    [Fact]
    public void Where_the_game_takes_no_orders_nothing_is_proposed()
    {
        _game.Supported = false;
        _desk.Propose(Fuel);
        Assert.Equal((PitDeskState.Nothing, 0), (_desk.State, _changes.Count));
    }

    [Theory]
    [InlineData(62f, null, null, true, "62 L")]
    [InlineData(62f, PitService.AllTyres, null, true, "62 L, 4 tyres")]
    [InlineData(62f, PitService.AllTyres, 1, true, "62 L, 4 wet tyres")]
    [InlineData(62f, PitService.AllTyres, 0, true, "62 L, 4 dry tyres")]
    // As the overlays show it: 58 litres are 15.32 gallons.
    [InlineData(58f, PitService.None, null, false, "15.4 gal, no tyres")]
    [InlineData(null, PitService.LeftFront | PitService.LeftRear | PitService.FastRepair, null, true, "left tyres, fast repair")]
    [InlineData(0f, PitService.RightFront | PitService.Windscreen, null, true, "no fuel, single tyres, windscreen")]
    public void The_card_says_in_a_few_words_what_would_be_set(float? litres, PitService? services, int? tyre, bool metric, string text) =>
        Assert.Equal(text, PitDesk.Describe(new PitOrder(litres, services, tyre), ['D', 'W'], new Units(metric, metric)));

    /// <summary>Takes orders and answers when the test says so; null = it falls over.</summary>
    private sealed class Game : IPitCommands
    {
        private TaskCompletionSource<PitOrderResult> _answer = new();
        public List<PitOrder> Orders { get; } = [];
        public bool Supported { get; set; } = true;

        public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop)
        {
            Orders.Add(order);
            return (_answer = new TaskCompletionSource<PitOrderResult>()).Task;
        }

        public void Answer(PitOrderResult? result)
        {
            if (result is { } good) _answer.SetResult(good);
            else _answer.SetException(new InvalidOperationException("test"));
        }
    }
}
