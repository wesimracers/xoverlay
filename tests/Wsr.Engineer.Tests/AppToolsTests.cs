using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>He asks for something in the program itself.</summary>
public sealed class AppToolsTests
{
    private static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: false);
    private readonly StandInHands _hands = new();

    private async Task<string> Ask(string tool, string arguments) => (await Sheet(tool, arguments)).ToJson();

    private Task<FactSheet> Sheet(string tool, string arguments) =>
        Knowledge.Everything.With(_hands).LookUpAsync(new ToolCall("c1", tool, arguments), null!, Rules, CancellationToken.None);

    [Fact]
    public async Task He_finds_a_setting_changes_it_and_can_say_what_it_is_now()
    {
        Assert.StartsWith("""{"program":{"setting_1":"Overlays / Relative / Cars ahead = 5 (can be: 1 to 20)"}""", await Ask("find_setting", """{"words":"relative cars ahead"}"""), StringComparison.Ordinal);
        var sheet = await Sheet("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"7"}""");
        Assert.StartsWith("""{"program":{"done":"yes","was":"5","now":"7"}""", sheet.ToJson(), StringComparison.Ordinal);
        var said = new SentenceCheck(Languages.Parse("en"), sheet, "show more cars").Check("Relative shows {program.now} cars ahead now.", brief: true);
        Assert.True(said.Ok, said.Complaint);
        Assert.Equal("Relative shows seven cars ahead now.", said.Text);
        // A number that is not what stands on the page now is not said.
        Assert.False(new SentenceCheck(Languages.Parse("en"), sheet, "show more cars").Check("Relative shows nine cars ahead now.", brief: true).Ok);
    }

    [Fact]
    public async Task What_did_not_work_is_told_with_its_reason()
    {
        Assert.StartsWith("""{"program":{"found":"no","settings_are_in":"Overlays / Relative, Race / Fuel"}""", await Ask("find_setting", """{"words":"zebra"}"""), StringComparison.Ordinal);
        Assert.Contains("It can be: 1 to 20.", await Ask("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"99"}"""), StringComparison.Ordinal);
        _hands.Fault = true;
        Assert.Contains("the log says why", await Ask("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"3"}"""), StringComparison.Ordinal);
        Assert.Contains("the log says why", await Ask("change_setting", "nonsense"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task His_wish_goes_to_the_workshop_in_his_own_words()
    {
        Assert.Contains("has begun", await Ask("change_program", """{"wish":"No Relative o carro de segurança não deve aparecer"}"""), StringComparison.Ordinal);
        Assert.Equal(["No Relative o carro de segurança não deve aparecer"], _hands.Wishes);
        _hands.Busy = "The workshop is still at work on his last wish.";
        Assert.Contains("still at work", await Ask("change_program", """{"wish":"and another thing"}"""), StringComparison.Ordinal);
        Assert.Contains("The wish is missing", await Ask("change_program", "{}"), StringComparison.Ordinal);
        Assert.Single(_hands.Wishes);
    }

    [Fact]
    public async Task Everything_else_is_looked_up_as_before()
    {
        var race = new RaceState(Core.Knowledge.NoKnowledge.Instance);
        var knows = Knowledge.Everything.With(_hands);
        Assert.Equal(Knowledge.Everything.LookUps.Count + 3, knows.LookUps.Count);
        Assert.Equal(knows.LookUps.Count, knows.LookUps.Select(tool => tool.Name).Distinct().Count());
        Assert.False((await knows.LookUpAsync(new ToolCall("c1", "get_car", """{"car":"ahead"}"""), race, Rules, CancellationToken.None)).ToJson().Contains("program", StringComparison.Ordinal));
    }
}

/// <summary>One setting, and a workshop that writes down what it is told.</summary>
internal sealed class StandInHands : IAppHands
{
    private string _value = "5";
    public List<string> Wishes { get; } = [];
    public string Busy { get; set; } = "";
    public bool Fault { get; set; }

    public Task<(IReadOnlyList<PageSetting> Found, string Places)> FindAsync(string words, CancellationToken stop) =>
        Task.FromResult<(IReadOnlyList<PageSetting>, string)>(words.Contains("relative", StringComparison.Ordinal) ? ([new("Overlays / Relative / Cars ahead", _value, "1 to 20", "")], "") : ([], "Overlays / Relative, Race / Fuel"));

    public Task<PageChange> SetAsync(string id, string value, CancellationToken stop)
    {
        if (Fault) throw new InvalidOperationException("a fault");
        if (!int.TryParse(value, out var number) || number is < 1 or > 20) return Task.FromResult(new PageChange(_value, _value, "It can be: 1 to 20."));
        var was = _value;
        return Task.FromResult(new PageChange(was, _value = value));
    }

    public Task<string> OrderAsync(string wish, CancellationToken stop)
    {
        if (Busy.Length == 0) Wishes.Add(wish);
        return Task.FromResult(Busy);
    }
}
