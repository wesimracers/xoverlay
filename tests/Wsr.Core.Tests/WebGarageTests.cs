using System.Net;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Web;

namespace Wsr.Core.Tests;

public sealed class WebGarageTests
{
    private readonly RaceState _race = new(NoKnowledge.Instance);
    private readonly GarageGuard _guard = new();
    private readonly Frame _frame = new() { SessionId = 7 };

    [Fact]
    public void The_garage_is_covered_at_once_and_opens_a_moment_later()
    {
        Assert.False(See(100));
        Assert.True(See(100.02, garage: true));
        Assert.True(See(160, garage: true));
        Assert.True(See(161.4));
        Assert.False(See(161.6));
    }

    [Fact]
    public void A_car_standing_in_the_garage_counts_as_well()
    {
        _frame.Player.InGarage = true;
        Assert.True(See(100));
    }

    [Fact]
    public void A_frozen_game_is_covered_because_nobody_knows_what_it_shows()
    {
        Assert.False(See(100));
        Assert.False(_guard.Covers(_race, gameRuns: true, 101.9));
        Assert.True(_guard.Covers(_race, gameRuns: true, 102.1));
        _race.GoSilent();
        Assert.True(_guard.Covers(_race, gameRuns: true, 500));
    }

    [Fact]
    public void Without_a_game_there_is_nothing_to_hide()
    {
        Assert.False(_guard.Covers(_race, gameRuns: false, 100));
        Assert.True(See(200, garage: true));
        _race.GoSilent();
        Assert.False(_guard.Covers(_race, gameRuns: false, 202));
    }

    [Fact]
    public void The_test_button_covers_for_ten_seconds_even_without_a_game()
    {
        _guard.CoverFor(10, 100);
        Assert.True(_guard.Covers(_race, gameRuns: false, 109.9));
        Assert.False(_guard.Covers(_race, gameRuns: false, 110.1));
    }

    [Theory]
    [InlineData("192.168.178.20", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("169.254.3.4", false)]
    [InlineData("fe80::1", false)]
    public void Only_addresses_of_a_home_network_are_offered_to_a_phone(string address, bool home) => Assert.Equal(home, HomeNetwork.IsPrivate(IPAddress.Parse(address)));

    private bool See(double clock, bool garage = false)
    {
        _frame.Clock = clock;
        _frame.Player.GarageScreenVisible = garage;
        _race.Update(_frame, RaceInfo.Empty);
        return _guard.Covers(_race, gameRuns: true, clock);
    }
}
