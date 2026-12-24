using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What the engineer says about a target lap: invented drivers with one fault each, against a coach who drives at the limit of the car.</summary>
public sealed class TargetTalkTests
{
    private static readonly TargetTurn[] Limit = TargetStage.AtTheLimit();
    private static readonly TargetLap Coach = TargetStage.Lap(Limit);
    private static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: false);

    /// <summary>A practice on the invented circuit, with its corners numbered as we count them, and the engineer beside it.</summary>
    private sealed class Evening
    {
        private readonly TargetStage _stage;
        private readonly Random _luck = new(1);

        public Evening(TargetLap? target = null, Action<AppSettings>? set = null, SessionKind kind = SessionKind.Practice)
        {
            _stage = new TargetStage(perSecond: 20, change: info => info with { Sessions = [new SessionItem(0, kind, "Session", double.NaN, -1)] });
            Settings.Engineer.TalkLevel = TalkLevel.Talkative;
            set?.Invoke(Settings);
            Race.Settings = Settings.Race;
            Race.Target.Choose(target);
            Director = new Director(Line, new StageDesk(), () => Settings);
        }

        public AppSettings Settings { get; } = new();
        public StageLine Line { get; } = new();
        public Director Director { get; }
        public RaceState Race => _stage.Race;
        /// <summary>After the engineer has looked.</summary>
        public Action? Then { get; set; }
        public IEnumerable<(string Text, Call Call)> Coached => Line.Heard.Where(heard => heard.Call.Name is "target.corner" or "coach").Select(heard => (heard.Text, heard.Call));

        /// <param name="spread">See <see cref="TargetStage.Human"/>.</param>
        public Evening Drive(TargetTurn[] driver, int laps, float spread = 0.3f)
        {
            for (var lap = 0; lap < laps; lap++) _stage.Drive(TargetStage.Lap(TargetStage.Human(driver, _luck, spread)), each: _ => Look());
            return this;
        }

        private void Look()
        {
            // An invented circuit has no official numbers.
            var corners = Race.Track.Corners;
            if (corners.Count > 0 && corners[0].Official == 0) Planted.Set<IReadOnlyList<Corner>>(Race.Track, nameof(TrackModel.Corners), [.. corners.Select(corner => corner with { Official = corner.Number })]);
            Line.Step(Race.Now);
            Director.Watch(Race);
            Then?.Invoke();
        }

        /// <summary>He asks and hears the answer.</summary>
        public string Ask(string question, Language language = Language.English)
        {
            Assert.True(Director.Handle(Hearing.Understand(question, language), Race), question);
            var before = Line.Heard.Count;
            Drive(Limit, 1);
            return Line.Heard[before..].First(heard => heard.Call.Name.StartsWith("answer.", StringComparison.Ordinal)).Text;
        }
    }

    // ---- on his own, in practice ----

    /// <summary>The proof that is wanted: exactly this corner, this reason and the right size, and nothing else.</summary>
    [Theory]
    [InlineData("brakes earlier", 2, "in turn three. The target brakes fifteen metres later.")]
    [InlineData("slower inside", 6, "in turn seven. The target carries more speed.")]
    [InlineData("throttle later", 8, "in turn nine. The target's on the throttle twenty metres earlier.")]
    [InlineData("lower gear", 7, "in turn eight. The target uses third gear.")]
    public void He_names_the_one_corner_that_costs_time_with_its_reason_and_its_size(string fault, int turn, string words)
    {
        var driver = fault switch
        {
            "brakes earlier" => TargetStage.BrakesEarlierAsHard(Limit, turn), "slower inside" => TargetStage.SlowerInside(Limit, turn), "throttle later" => TargetStage.ThrottleLater(Limit, turn), _ => TargetStage.LowerGear(Limit, turn),
        };
        var evening = new Evening(Coach).Drive(driver, 20);
        var truth = TargetStage.Lap(driver).Time - Coach.Time;
        Assert.All(evening.Coached, heard =>
        {
            Assert.EndsWith(" " + words, heard.Text, StringComparison.Ordinal);
            Assert.Equal(truth, heard.Call.Line!.Facts.First(fact => fact.Path == "target_corner.lost_s").Value, 0.1f);
        });
        // Not on every lap the same.
        Assert.InRange(evening.Coached.Count(), 1, 3);
    }

    [Fact]
    public void Whoever_drives_like_the_target_hears_nothing_about_corners()
    {
        Assert.Empty(new Evening(Coach).Drive(Limit, 14).Coached);
    }
}
