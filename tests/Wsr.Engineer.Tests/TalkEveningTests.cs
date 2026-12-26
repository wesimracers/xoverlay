using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Spoken = Wsr.Engineer.Talk.Spoken;

namespace Wsr.Engineer.Tests;

/// <summary>
/// Whole evenings in which everything happens at the worst moment: the button, services that stall, break off, refuse or lie, a
/// director who calls, settings that change. Every piece of sound is looked at. The same number gives the same evening.
/// </summary>
[Collection(FactTests.FactsCollection.Name)]
public sealed class TalkEveningTests
{
    /// <summary>More of them for a long check: WSR_EVENINGS=5000. WSR_FIRST=17 begins with that one.</summary>
    private static readonly int Evenings = Number("WSR_EVENINGS", 40), First = Number("WSR_FIRST", 1);

    [Fact]
    public void Nothing_that_goes_wrong_makes_him_say_something_wrong_or_leaves_something_open()
    {
        List<string> faults = [];
        for (var seed = First; seed < First + Evenings && faults.Count < 5; seed++)
            if (new Evening(seed).Live() is { } fault) faults.Add($"evening {seed}: {fault}");
        Assert.True(faults.Count == 0, string.Join("\n\n", faults));
    }

    private static int Number(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), out var number) ? number : otherwise;

    private sealed class Evening
    {
        /// <summary>A word that stands only in sentences that must never be heard.</summary>
        private const string Wrong = "zebra";
        private static readonly string[] Letters = ["alpha", "bravo", "delta", "echo", "golf", "hotel", "india", "kilo", "lima", "oscar"];
        private static readonly string[] Providers = ["xai", "windows", "openai", "none"];
        private readonly Random _random;
        private readonly TalkStage _stage;
        private readonly List<string> _diary = [];
        private readonly double _trouble;
        private readonly List<(int Question, double At, double Within)> _asked = [];
        private readonly List<double> _downs = [];
        private readonly Dictionary<int, string> _owners = [];
        private int _question = -1, _calls;
        private bool _isDown;
        private string? _fault;
        private Spoken? _last;
        private Call? _prepared;
        private int _heardBefore;

        public Evening(int seed)
        {
            _random = new Random(seed);
            _trouble = _random.Next(3) switch { 0 => 0, 1 => 0.1, _ => 0.4 };
            _stage = new TalkStage(prepare: Choose);
            _stage.Speaker.OnPlay = Look;
            Note($"voice {_stage.Settings.Voice.Provider}, quick {_stage.HasBrain}, deep {_stage.HasOther}, ears {_stage.HasVoice}, trouble {_trouble}");
            _stage.Direct = Direct;
            _stage.LookUps.Clear();
            _stage.LookUps.Add(OtherAi.GetCar);
            foreach (var brain in new[] { _stage.Brain, _stage.Other })
            {
                brain.Answers = Answer;
                brain.OnRun = () =>
                {
                    // It does not want to answer, or runs out of words.
                    brain.Ends = _random.NextDouble() < _trouble / 3 ? _random.Next(2) == 0 ? StopReason.Refused : StopReason.CutOff : StopReason.Finished;
                    return Next(Trouble.Hangs, Trouble.Fails, Trouble.Breaks);
                };
            }
            _stage.Voice.OnConnect = () => Next(Trouble.Hangs, Trouble.Fails);
            _stage.Voice.OnQuestion = () => Next(Trouble.Hangs, Trouble.Fails, Trouble.Breaks);
            _stage.Voice.OnSentence = () => Next(Trouble.Hangs, Trouble.Fails, Trouble.Breaks);
            _stage.Mouth.OnSentence = () => Next(Trouble.Hangs, Trouble.Fails);
            _stage.Ears.OnClip = () => Next(Trouble.Hangs, Trouble.Fails);
        }

        private Trouble Next(params Trouble[] choice)
        {
            _stage.Voice.Understands = Between(0.1, _random.NextDouble() < _trouble ? 14 : 1.5);
            _stage.Voice.Begins = Between(0.1, _random.NextDouble() < _trouble ? 6 : 1);
            _stage.Voice.Opens = Between(0, _random.NextDouble() < _trouble ? 8 : 0.8);
            _stage.Voice.Stalls = Between(0, 2);
            _stage.Mouth.FirstSound = Between(0.1, _random.NextDouble() < _trouble ? 8 : 2);
            _stage.Brain.FirstWord = Between(0.2, _random.NextDouble() < _trouble ? 9 : 2);
            _stage.Other.FirstWord = Between(1, _random.NextDouble() < _trouble ? 60 : 8);
            var trouble = _random.NextDouble() < _trouble ? choice[_random.Next(choice.Length)] : Trouble.None;
            if (trouble != Trouble.None) Note($"trouble: {trouble}");
            return trouble;
        }

        private void Choose(TalkStage stage)
        {
            var provider = Providers[_random.Next(Providers.Length)];
            stage.Settings = new EngineerSettings { Voice = new() { Provider = provider }, StayConnected = _random.Next(4) == 0, Character = (Character)_random.Next(3) };
            stage.Writes = provider == "none";
            stage.Voice.Exact = stage.Mouth.Exact = provider != "openai";
            stage.Voice.Bills = provider == "openai";
            stage.HasBrain = _random.Next(8) != 0;
            stage.HasOther = _random.Next(3) != 0;
            stage.HasVoice = _random.Next(10) != 0;
        }

        private double Between(double from, double to) => from + (_random.NextDouble() * (to - from));

        private void Note(string what)
        {
            if (_diary.Count > 40) _diary.RemoveAt(0);
            _diary.Add($"{_stage.Now:0.00} {what}");
        }

        /// <summary>A name for a question or a call that is no number and stands in no other sentence.</summary>
        private static string Name(int number) => $"{Letters[number / 100 % 10]} {Letters[number / 10 % 10]} {Letters[number % 10]}";

        public string? Live()
        {
            for (double end = 150, tick = 1; _stage.Now < end && _fault is null;)
            {
                Happen();
                for (var until = _stage.Now + Between(0.02, _random.Next(4) == 0 ? 8 : 1.5); _stage.Now < until && _fault is null;)
                {
                    Pass();
                    if (_stage.Now < tick) continue;
                    tick++;
                    _stage.Radio.Tick();
                }
            }
            if (_isDown) Up();
            // Whatever has gone wrong: some time later he is silent again.
            for (var end = _stage.Now + 200; _stage.Radio.State != LineState.Silent && _fault is null; Pass())
                if (_stage.Now > end) Fail($"he never comes to rest: {_stage.Radio.State}");
            for (var second = 0; second < 12 && _fault is null; second++)
            {
                _stage.Radio.Tick();
                for (var i = 0; i < 100; i++) Pass();
            }
            if (_stage.Voice is { Bills: true, Open: > 0 } && !_stage.Settings.StayConnected) Fail($"{_stage.Voice.Open} lines are open that cost money");
            CheckAnswers();
            _ = _stage.Radio.DisposeAsync().AsTask();
            _stage.Run(20);
            if (_stage.Voice.Open > 0) Fail("a line is still open after the end");
            if (_stage.Microphone.Open > 0) Fail("the microphone is still open");
            if (_stage.Brain.Started != _stage.Brain.Paid || _stage.Other.Started != _stage.Other.Paid) Fail("a brain still works for nobody, and nobody counts it");
            return _fault is null ? null : $"{_fault}\n  {string.Join("\n  ", _diary)}";
        }

        // ---- what happens ----

        private void Happen()
        {
            var state = _stage.Radio.State;
            switch (_random.Next(22))
            {
                case < 6 when !_isDown: Down(); break;
                case < 10 when _isDown: Up(); break;
                case 6 or 7 when state == LineState.Silent && _prepared is { } prepared:
                    Note($"say what was prepared: {prepared.Line!.Text}");
                    _prepared = null;
                    _stage.Radio.Say(prepared);
                    break;
                case 8 or 9 when state == LineState.Silent: Say(urgency: _random.Next(1, 4)); break;
                case 10: Say(urgency: 0); break;
                case 11 or 12:
                    _prepared = NewCall(urgency: 3) with { Free = _random.Next(2) == 0 };
                    Note($"prepare: {_prepared.Line!.Text}");
                    _stage.Radio.Prepare(_prepared);
                    break;
                case 13:
                    Note("stop");
                    _stage.Radio.Stop();
                    break;
                case 14 or 15: _stage.Radio.Busy = !_stage.Radio.Busy; break;
                case 16: _stage.Radio.InCar = !_stage.Radio.InCar; break;
                case 17 when _random.Next(3) == 0:
                    Note("another session");
                    _stage.Radio.NewSession();
                    break;
                case 18 when _random.Next(3) == 0:
                    Choose(_stage);
                    Note($"other settings: {_stage.Settings.Voice.Provider}, quick {_stage.HasBrain}, deep {_stage.HasOther}, ears {_stage.HasVoice}");
                    _stage.Radio.Use(_stage.Setup);
                    _stage.Settle();
                    // His question ends with it, also while he is still asking.
                    _asked.RemoveAll(asked => asked.Question == _question);
                    (_isDown, _last, _heardBefore) = (false, _stage.Radio.Last, _stage.Speaker.Words.Count);
                    break;
                case 20 when _random.Next(4) == 0:
                    // The thread of the race hangs in a driver, and later it comes back.
                    _stage.Race.Delay = double.IsInfinity(_stage.Race.Delay) ? 0.016 : double.PositiveInfinity;
                    Note($"the race thread {(double.IsInfinity(_stage.Race.Delay) ? "hangs" : "is back")}");
                    break;
                case 21 when _random.Next(4) == 0:
                    _stage.Speaker.Dead = !_stage.Speaker.Dead;
                    Note($"headset {(_stage.Speaker.Dead ? "pulled out" : "plugged in")}");
                    // Nobody can hear an answer now.
                    _asked.Clear();
                    break;
                case 19 when _random.Next(4) == 0:
                    Note("no");
                    _stage.Radio.TakeBack(_stage.Race.State);
                    break;
            }
            _stage.Settle();
        }

        private void Down()
        {
            // Pressed again before he had quite let go: it is still the same question.
            var isSame = _stage.Radio.State == LineState.Listening;
            if (!isSame) _question++;
            _downs.Add(_stage.Now);
            var question = isSame ? _stage.Saying : $"Question {Name(_question)}, {(_random.Next(4) == 0 ? "what about fuel" : "what do you think of it")}?";
            Note($"button down: {question}");
            _stage.Down(question);
            _isDown = true;
            if (_random.Next(5) != 0) return;
            // A touch, or a finger that slips.
            for (var until = _stage.Now + Between(0.02, 0.3); _stage.Now < until;) Pass();
            Up();
        }

        private void Up()
        {
            _isDown = false;
            Note("button up");
            _stage.Up();
            // Who only reads sees all the time that he thinks. Who hears him gets a word soon, whatever the services do.
            // Without ears he has said that he hears nothing as soon as the button was down.
            if (_stage.Now - _downs[^1] > 0.26 && !_stage.Speaker.Dead) _asked.Add((_question, _stage.Setup.Line is null ? _downs[^1] : _stage.Now, _stage.Writes ? 130 : 9));
        }

        private void Say(int urgency)
        {
            var call = NewCall(urgency);
            Note($"say ({urgency}): {call.Line!.Text}");
            _stage.Radio.Say(call);
        }

        private Call NewCall(int urgency)
        {
            var text = $"This is call {Name(++_calls)} for you.";
            return new Call("answer.gap-ahead", new FactSheet(new(true, true), true), Room: 5, Until: _stage.Now + Between(3, 60), Line: new Line("answer.gap-ahead", urgency, text, [], 3));
        }

        private bool Direct(Heard heard, RaceState race)
        {
            if (heard.Kind is not (HeardKind.Order or HeardKind.Question) || _random.Next(5) == 0) return false;
            Say(urgency: 1);
            return true;
        }

        private string[] Answer(BrainRequest request)
        {
            if (request.History is not [.., var last]) return [];
            // His own words for a call.
            if (request.History[0] is RaceFacts { Json: var first } && first.StartsWith("{\"say_this", StringComparison.Ordinal)) return [_random.Next(2) == 0 ? "Something else for you." : $"This has two laps of {Wrong}."];
            var question = request.History.OfType<DriverSaid>().Last().Text;
            var about = question[9..question.IndexOf(',', StringComparison.Ordinal)];
            if (last is RaceFacts { Json: var json } && json.StartsWith("{\"not_spoken", StringComparison.Ordinal) && _random.Next(3) != 0) return [$"Now {about} is right, fuel for {{fuel.left_laps}}."];
            return _random.Next(12) switch
            {
                0 => [$"Ruiz is closing in on you, {about} {Wrong}. And Moreau is pulling away from you, {Wrong}."],
                1 => [$"First of all {about} is fine. Ruiz is closing in on you, {Wrong}. And Moreau is pulling away from you, {Wrong}."],
                2 when request.MayLookUp => ["tool:get_car {\"car\":\"63\"}"],
                4 when request.MayLookUp => ["tool:remind_me {\"when\":\"in_laps\",\"number\":3,\"car\":\"not_said\",\"tell\":\"fuel\",\"for_laps\":0,\"words\":\"\"}"],
                5 when request.MayLookUp => [$"Well, {about} it is.", "tool:note_forecast {\"periods\":[{\"from_min\":20,\"to_min\":0,\"chance_pct\":60,\"rain\":\"light\"}]}"],
                6 when request.MayLookUp => ["tool:remind_me {\"when\":\"never\"}", "tool:get_car {}"],
                7 => [],
                8 => [$"To {about} I say fuel for {{fuel.left_laps}}. Then we look at it again. After that {about} is over."],
                _ => [$"The answer to {about} is fuel for {{fuel.left_laps}}."],
            };
        }

        // ---- what must be true ----

        private void Fail(string what) => _fault ??= $"{_stage.Now:0.00} {what}";

        private void Pass()
        {
            _stage.Run(TalkStage.Step);
            var (state, playing) = (_stage.Radio.State, _stage.Speaker.IsPlaying);
            if (playing && state != LineState.Speaking) Fail($"sound is heard, but he says he is {state}");
            // Without ears he does not listen: he has said so at once, however long the button stays down.
            if (_isDown && state != LineState.Listening && _stage.Setup.Line is not null) Fail($"the button is down, but he is {state}");
            if (_stage.Radio.Last is not { } last || last == _last) return;
            // He never believes that more was heard than really was, a word that was half out aside. It may be less: how long a
            // sentence takes is a guess as long as its end has not arrived.
            _last = last;
            Note($"heard{(last.Whole ? "" : ", not whole")}: {last.Text}");
            // The first word of what comes next may be out already.
            var count = _stage.Speaker.Words.FindLastIndex(word => word.At < _stage.Now - (TalkStage.Step / 2)) + 1;
            var heard = count - _heardBefore;
            _heardBefore = count;
            var words = last.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (!_stage.Writes && !last.Whole && words > 0 && (words > heard + 1 || words < (heard / 2) - 2)) Fail($"he believes that {words} words were heard, and it were {heard}: \"{last.Text}\"");
            // When a line breaks in the last third of a sentence, nobody can tell that a word is missing.
            var ending = last.Text.Split(". ")[^1].Split(' ').Length;
            if (last.Whole && !_stage.Writes && heard < words - (int)(0.4 * ending)) Fail($"he believes that all of \"{last.Text}\" was heard, and it were {heard} words");
        }

        private void Look(int number)
        {
            var text = _stage.Texts[number];
            if (!_diary.LastOrDefault("").EndsWith(text, StringComparison.Ordinal)) Note($"sound: {text}");
            if (text.Contains(Wrong, StringComparison.Ordinal)) Fail($"a sentence that is wrong: \"{text}\"");
            if (_isDown && _stage.Setup.Line is not null) Fail($"\"{text}\" while the driver talks");
            for (var question = 0; question < _question; question++)
                if (text.Contains(Name(question), StringComparison.Ordinal) && !text.StartsWith("This is call", StringComparison.Ordinal)) Fail($"\"{text}\" answers question {question}, and {_question} was asked since");
            // Two that speak at once: something of somebody else has not come to its end.
            var owner = text.StartsWith("This is call", StringComparison.Ordinal) ? text : text.Contains(" fuel for ", StringComparison.Ordinal) ? $"answer {_question}" : "";
            if (owner.Length > 0 && _stage.Speaker.IsPlaying && _owners.GetValueOrDefault(_stage.Speaker.Playing) is { Length: > 0 } other && other != owner) Fail($"\"{text}\" while \"{other}\" is still heard");
            _owners[number] = owner;
        }

        /// <summary>Whoever has asked gets something to hear, or at least to read, unless he has pressed the button again.</summary>
        private void CheckAnswers()
        {
            foreach (var (question, at, within) in _asked)
            {
                if (_downs.Exists(down => down > at && down < at + within)) continue;
                if (_stage.Speaker.Words.Exists(word => word.At > at && word.At < at + within)) continue;
                if (!_stage.Cards.Exists(card => card.Clock > at && card.Clock < at + within && card.Speaker != "YOU")) Fail($"question {question}, asked at {at:0.00}, was never answered");
            }
        }
    }
}
