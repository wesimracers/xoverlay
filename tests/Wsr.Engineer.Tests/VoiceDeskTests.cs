using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>A Windows in English, and an engineer who is to speak Portuguese and Spanish too.</summary>
public sealed class VoiceDeskTests
{
    private readonly FakeTime _time = new();
    private readonly Packages _packages = new();
    private readonly VoiceDesk _desk;
    private List<VoiceInfo> _voices = [Voice("Zira", "en-US"), Voice("David", "en-US")];
    private bool _plays;
    private int _looks;

    public VoiceDeskTests() => _desk = new VoiceDesk(() => _voices, () => _looks++, _packages, () => _plays, static work => work(), static () => { }, _time);

    private static VoiceInfo Voice(string name, string language) => new(name, name, [language]);

    private void PutIn() => _voices = [.. _voices, Voice("Maria", "pt-BR"), Voice("Helia", "pt-PT"), Voice("Helena", "es-ES"), Voice("Sabina", "es-MX")];

    /// <summary>Until everything in the background is over.</summary>
    private void Finish()
    {
        for (var i = 0; i < 400 && !_desk.Work.IsCompleted; i++)
        {
            _time.Advance(1);
            Thread.Sleep(5);
        }
        Assert.True(_desk.Work.IsCompletedSuccessfully);
    }

    [Fact]
    public void Two_languages_are_missing_and_one_click_gets_all_four_packages()
    {
        Assert.Equal(new VoicesState(VoicesStep.Missing, "Portuguese and Spanish", 160), _desk.State);
        _packages.Ends = () =>
        {
            Assert.Equal(VoicesStep.Working, _desk.State.Step);
            // A second click while Windows works asks for nothing.
            _desk.Install();
            PutIn();
            return 0;
        };
        _desk.Install();
        Finish();
        Assert.Equal(["pt-BR pt-PT es-ES es-MX"], _packages.Asked);
        Assert.Equal(1, _looks);
        Assert.Equal(new VoicesState(VoicesStep.Complete, Text: "He has voices for Portuguese and Spanish now."), _desk.State);
    }

    [Fact]
    public void Only_what_is_missing_is_asked_for()
    {
        _voices = [Voice("Maria", "pt-BR"), Voice("Helena", "es-ES")];
        Assert.Equal("English and Portuguese and Spanish", _desk.State.Languages);
        _desk.Install();
        Finish();
        Assert.Equal(["en-US pt-PT es-MX"], _packages.Asked);
    }

    [Fact]
    public void Before_Windows_has_named_its_voices_nothing_is_claimed()
    {
        _voices = [];
        Assert.Equal(new VoicesState(VoicesStep.Complete), _desk.State);
        _desk.Install();
        Assert.Empty(_packages.Asked);
    }

    [Theory]
    [InlineData(1223, false, VoicesStep.Missing, "Nothing was changed.")]
    [InlineData(0, true, VoicesStep.NeedsApp, "")]
    [InlineData(3010, true, VoicesStep.NeedsWindows, "Restart Windows once")]
    [InlineData(0, false, VoicesStep.Failed, "0x00000000")]
    [InlineData(-2146498529, false, VoicesStep.Failed, "0x800F081F")]
    public void What_Windows_says_at_the_end_is_not_enough_the_voices_must_be_there(int code, bool isOnDisk, VoicesStep step, string text)
    {
        (_packages.Ends, _packages.IsThere) = (() => code, isOnDisk);
        _desk.Install();
        Finish();
        Assert.Equal(step, _desk.State.Step);
        Assert.Contains(text, _desk.State.Text, StringComparison.Ordinal);
        Assert.Equal(code == IVoicePackages.Refused ? 0 : 1, _looks);
        // However it has ended: as soon as there are voices all is well, and the offer is gone.
        PutIn();
        Assert.Equal(VoicesStep.Complete, _desk.State.Step);
    }

    [Fact]
    public void Not_beside_a_game_and_not_while_an_update_waits_for_a_restart()
    {
        _plays = true;
        _desk.Install();
        Assert.Equal((VoicesStep.Missing, "Not while a game runs."), (_desk.State.Step, _desk.State.Text));
        (_plays, _packages.WaitsForRestart) = (false, true);
        _desk.Install();
        Assert.Equal(VoicesStep.NeedsWindows, _desk.State.Step);
        Assert.Contains("An update of Windows waits for a restart", _desk.State.Text, StringComparison.Ordinal);
        Assert.Empty(_packages.Asked);
    }

    [Fact]
    public void A_fault_of_ours_is_told_like_one_of_Windows()
    {
        _packages.Ends = static () => throw new InvalidOperationException("no Dism");
        _desk.Install();
        Finish();
        Assert.Equal(VoicesStep.Failed, _desk.State.Step);
        _packages.Ends = () =>
        {
            PutIn();
            return 0;
        };
        _desk.Install();
        Finish();
        Assert.Equal(VoicesStep.Complete, _desk.State.Step);
    }

    private sealed class Packages : IVoicePackages
    {
        public List<string> Asked { get; } = [];
        public Func<int> Ends { get; set; } = static () => 0;
        public bool IsThere { get; set; }
        public bool WaitsForRestart { get; set; }
        public bool Has(string language) => IsThere;
        public Task<int> AddAsync(IReadOnlyList<string> languages)
        {
            Asked.Add(string.Join(' ', languages));
            return Task.FromResult(Ends());
        }
        public void OpenSettings() => Asked.Add("settings");
    }
}
