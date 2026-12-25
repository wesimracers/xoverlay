using System.Text;
using Wsr.Core.Util;

namespace Wsr.Engineer.Tests;

/// <summary>
/// A simulated driver for a whole evening: he listens, thinks for some seconds, answers with words or with the buttons on his wheel, works
/// off the list in the garage and drives. What he feels comes from the truth about the car and not from any number of the app. Everything
/// that is said and done is written down, to be read like a driver would hear it.
/// </summary>
internal sealed class GarageDriver(GarageStage stage)
{
    private readonly Random _random = new(5);
    private readonly StringBuilder _talk = new();
    private int _heard;
    private readonly double _began = stage.Now - 8;
    private Dictionary<string, string> _before = stage.Values, _first = stage.Values;
    private string _card = "";

    public int Minutes { get; init; } = 45;
    /// <summary>In his own words, and whether it comes before he touches the throttle. Null = he cannot tell.</summary>
    public string Complaint { get; init; } = "It pushes.";
    public bool? IsBefore { get; init; } = false;
    public string Offer { get; init; } = "Quick.";
    public string Origin { get; init; } = "It's my own.";
    /// <summary>He only uses the four buttons for tests, and "yes" and "no".</summary>
    public bool ByButtons { get; init; }
    /// <summary>He says that he wants to test. Else he drives, and waits for what the engineer brings.</summary>
    public bool Tests { get; init; } = true;
    /// <summary>What he says to "one more thing, or is it fine now?" by the number of the question. One more when nothing is said here.</summary>
    public Dictionary<int, string> Contents { get; init; } = [];
    /// <summary>Seconds a lap that he can feel, and how often he is wrong about it.</summary>
    public float Feels { get; init; } = 0.12f;
    public float Wrong { get; init; } = 0.1f;
    /// <summary>What he likes besides the time: more of it feels better.</summary>
    public Func<IReadOnlyDictionary<string, string>, float> Taste { get; init; } = static _ => 0;
    /// <summary>What goes wrong, by the number of the time he goes out: "forgets", "more", "slow lap".</summary>
    public Dictionary<int, string> Trouble { get; init; } = [];
    /// <summary>What he answers to "I'd do this, agreed?" by the number of the question. Yes when nothing is said here.</summary>
    public Dictionary<int, string> Decisions { get; init; } = [];

    public string Talk => _talk.ToString();
    public int Outs { get; private set; }
    public int Asked { get; private set; }
    public int Wanted { get; private set; }
    /// <summary>The names of the calls he has heard.</summary>
    public IEnumerable<string> Calls => stage.Line.Heard.Select(heard => heard.Call.Name);

    /// <summary>Until the test is over, or as long as he has.</summary>
    /// <param name="until">Somebody else wants to go on from here.</param>
    public GarageDriver Evening(double minutes, Func<bool>? until = null)
    {
        if (Tests && stage.Lab.ForAi().Test is null && !stage.Said.Contains("setup.time"))
        {
            stage.Live(3);
            Answer("I want to test something.", CommandKind.Confirm);
        }
        else if (!Tests && !stage.Drives && stage.Laps.Count == 0) Drive();
        for (var end = stage.Now + (minutes * 60); stage.Now < end;)
        {
            if (until?.Invoke() == true) return this;
            if (Listen() is { } call)
            {
                React(call);
                if (call is "setup.later" or "setup.no-time" or "setup.none" or "lead.fine") return this;
                // At the end he may have to put on the car again what he keeps: that is said behind it.
                if (call is "test.done" or "lead.done") end = Math.Min(end, stage.Now + 20);
            }
            else stage.Live(0.5);
        }
        if (Calls.LastOrDefault() is not ("test.done" or "test.trust" or "lead.done")) Note("(The time is over.)");
        return this;
    }

    /// <summary>The next thing he hears, when it has been said to its end.</summary>
    private string? Listen()
    {
        ShowCard();
        if (_heard >= stage.Line.Heard.Count) return null;
        var (from, _, text, call) = stage.Line.Heard[_heard++];
        Note($"Engineer: {text}", from);
        return call.Name;
    }

    private void Note(string text, double at = double.NaN)
    {
        var seconds = (int)((double.IsNaN(at) ? stage.Now : at) - _began);
        _talk.AppendLine($"{seconds / 60,3}:{seconds % 60:00}  {text}");
    }

    private void ShowCard()
    {
        var card = stage.Desk.Card;
        var text = new StringBuilder();
        if (card.Steps.Count > 0)
        {
            text.Append($"{(card.Title.Length > 0 ? card.Title : "TO DO")}: ").AppendJoin("; ", card.Steps.Select(step => $"{(step.Done == true ? "[x]" : "[ ]")} {step.Text}{(step.From.Length > 0 ? $" {step.From} ->" : "")} {step.To}"));
        }
        if (card.Proposal.Length > 0) text.Append($" | yes = {card.Proposal}");
        if (card.Keys.Count > 0 && ByButtons) text.Append(" | ").AppendJoin(", ", card.Keys.Select(key => $"{key.Button} = {key.Meaning}"));
        if (text.ToString() == _card) return;
        _card = text.ToString();
        if (_card.Length > 0) Note($"            [card] {_card}");
    }

    private void React(string call)
    {
        switch (call)
        {
            case "lead.ask":
                // "The rear stepped out three times. Do you feel it too?" With the buttons the front and "yes" are the same one.
                var isLoose = Complaint.Contains("rear", StringComparison.Ordinal);
                var isMeasured = stage.Line.Heard[_heard - 1].Call.Facts.Facts.Any(fact => fact.Path == "lead.corners");
                Answer(!isMeasured ? Complaint : isLoose ? "Yes." : "No.", isMeasured == isLoose ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore);
                break;
            case "lead.come-in" or "lead.off" or "lead.copy" when stage.Drives: ComeIn(); break;
            case "lead.why": Work(); break;
            case "lead.still":
                stage.Live(240);
                ComeIn();
                break;
            case "lead.on": Drive(); break;
            case "lead.how": Answer(Feeling(out var feels), feels); break;
            case "lead.better":
                Wanted++;
                var content = Contents.GetValueOrDefault(Wanted, "One more.");
                Answer(content, content == "One more." ? CommandKind.BetterThanBefore : CommandKind.SameAsBefore);
                break;
            case "lead.done" when stage.Desk.Card.Steps.Count > 0: DoTheList(); break;
            case "setup.time" or "setup.heard" or "setup.time-short": Answer($"About {Minutes} minutes.", CommandKind.NextTestStep); break;
            case "setup.complaint": Answer(Complaint, CommandKind.BetterThanBefore); break;
            case "test.when":
                if (IsBefore is { } before) Answer(before ? "Before." : "After.", before ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore);
                else Answer("I can't tell.", CommandKind.NextTestStep);
                break;
            case "setup.origin": Answer(Origin, Origin.Contains("own", StringComparison.Ordinal) ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore); break;
            case "setup.offer": Answer(Offer, Offer.StartsWith("Quick", StringComparison.Ordinal) ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore); break;
            case "test.first-run" or "test.ready": Drive(); break;
            case "test.change" or "test.back" or "test.load": Work(); break;
            case "test.wrong":
                Note("(He comes back in.)");
                stage.ComeIn();
                stage.Live(6);
                DoTheList();
                break;
            case "test.enough": ComeIn(); break;
            case "test.feeling": Answer(Feeling(out var button), button); break;
            case "test.choose":
                Asked++;
                var decision = Decisions.GetValueOrDefault(Asked, "Yes.");
                Answer(decision, decision switch { "Yes." => CommandKind.Confirm, "Keep it." => CommandKind.BetterThanBefore, "Once more." => CommandKind.SameAsBefore, _ => CommandKind.WorseThanBefore });
                break;
            case "test.stop-changing": Answer("OK, go back.", CommandKind.WorseThanBefore); break;
            case "test.done" or "test.save" when stage.Desk.Card.Steps.Count > 0: DoTheList(); break;
        }
    }

    /// <summary>What he says here in English, in the four other languages of the engineer: Brazil, Portugal, Spain, Latin America.</summary>
    private static readonly Dictionary<string, string[]> Tongues = new()
    {
        ["About # minutes."] = ["Uns # minutos.", "Uns # minutos.", "Unos # minutos.", "Como # minutos."],
        ["It pushes."] = ["Tá saindo de frente.", "Foge de frente.", "Se va de morro.", "Se va de trompa."],
        ["The rear steps out."] = ["A traseira escapa.", "A traseira foge.", "La trasera se va.", "La cola se va."],
        ["Before."] = ["Antes.", "Antes.", "Antes.", "Antes."], ["After."] = ["Depois.", "Depois.", "Después.", "Después."],
        ["I can't tell."] = ["Não sei dizer.", "Não sei dizer.", "No sabría decirte.", "No sabría decirte."],
        ["It's my own."] = ["É meu mesmo.", "É minha.", "Es mío.", "Es mío."], ["I bought it."] = ["Eu comprei.", "Comprei-a.", "Lo compré.", "Lo compré."],
        ["Quick."] = ["Testes rápidos.", "Testes rápidos.", "Pruebas rápidas.", "Pruebas rápidas."], ["One, properly."] = ["Uma só, direito.", "Uma só, a sério.", "Una sola, bien.", "Una sola, bien."],
        ["Yes."] = ["Sim.", "Sim.", "Sí.", "Sí."], ["Keep it."] = ["Fica com ele.", "Fica com ela.", "Me lo quedo.", "Me lo quedo."], ["Once more."] = ["Mais uma vez.", "Mais uma vez.", "Otra vez.", "Otra vez."],
        ["Go back."] = ["Volta pro anterior.", "Volta à anterior.", "Vuelve al anterior.", "Vuelve al anterior."], ["OK, go back."] = ["Tá, volta.", "Está bem, volta atrás.", "Vale, volvemos.", "Dale, volvamos."],
        ["I want to test something."] = ["Quero testar alguma coisa.", "Quero testar alguma coisa.", "Quiero probar algo.", "Quiero probar algo."], ["One more."] = ["Mais uma.", "Mais uma.", "Una más.", "Una más."],
        ["It's fine now."] = ["Já tá bom.", "Já está bom.", "Ya está bien.", "Ya está bien."], ["Not now."] = ["Agora não.", "Agora não.", "Ahora no.", "Ahora no."], ["It's fine."] = ["Tá bom.", "Está bom.", "Está bien.", "Está bien."],
        ["Better."] = ["Melhor.", "Melhor.", "Mejor.", "Mejor."], ["Worse."] = ["Pior.", "Pior.", "Peor.", "Peor."], ["Feels the same."] = ["Tá igual.", "Está igual.", "Igual.", "Igual."],
    };

    private string InHisTongue(string english)
    {
        var number = string.Concat(english.Where(char.IsAsciiDigit));
        var at = stage.Settings.Engineer.Language switch { "pt-BR" => 0, "pt-PT" => 1, "es-ES" => 2, "es-419" => 3, _ => -1 };
        return at >= 0 && Tongues.TryGetValue(number.Length == 0 ? english : english.Replace(number, "#", StringComparison.Ordinal), out var known) ? known[at].Replace("#", number, StringComparison.Ordinal) : english;
    }

    /// <summary>He thinks for some seconds.</summary>
    private void Answer(string words, CommandKind button)
    {
        stage.Live(2 + (3 * _random.NextDouble()));
        if (ByButtons)
        {
            Note($"Driver:   <{Name(button)}>");
            stage.Press(button);
            stage.Live(0.5);
            return;
        }
        words = InHisTongue(words);
        Note($"Driver:   {words}");
        if (!stage.Tell(words)) Note("          (The engineer does not understand that without a brain.)");
    }

    private static string Name(CommandKind button) => button switch
    {
        CommandKind.BetterThanBefore => "Feels better", CommandKind.SameAsBefore => "Feels the same", CommandKind.WorseThanBefore => "Feels worse", CommandKind.NextTestStep => "Next test step", CommandKind.Confirm => "Confirm", _ => "No, leave it",
    };

    private void Drive()
    {
        // In LMU he hears only on the track that everything is right.
        if (stage.Drives) return;
        stage.Live(8 + (10 * _random.NextDouble()));
        Outs++;
        var trouble = Trouble.GetValueOrDefault(Outs, "");
        Note($"(He goes out{(trouble.Length > 0 ? $", {trouble}" : "")}.)");
        stage.GoOut();
        if (trouble != "slow lap") return;
        // His fourth lap is a mess.
        stage.LapEnds = lap => stage.Mistake = lap == 3 ? 6 : 0;
    }

    private void ComeIn()
    {
        // The feeling is fresh now.
        if (stage.Line.Heard[_heard - 1].Text.Contains('?', StringComparison.Ordinal))
        {
            var words = Feeling(out var button);
            Answer(words, button);
        }
        stage.LapEnds = null;
        stage.Live(20);
        Note($"(He comes in. Laps: {string.Join(", ", stage.Laps.TakeLast(5).Select(lap => $"{lap:0.0}"))})");
        stage.ComeIn();
        stage.Live(3);
    }

    /// <summary>He works off what is on the card. Somebody who works by his own word says when it is done.</summary>
    private void Work()
    {
        if (stage.Drives)
        {
            Note("(He comes back in.)");
            stage.ComeIn();
        }
        stage.Live(10 + (15 * _random.NextDouble()));
        var trouble = Trouble.GetValueOrDefault(Outs + 1, "");
        if (trouble == "forgets")
        {
            Trouble.Remove(Outs + 1);
            Outs++;
            Note("(He forgets the change and goes out.)");
            stage.GoOut();
            return;
        }
        DoTheList(trouble == "more");
    }

    /// <param name="andMore">He turns something nobody has asked for.</param>
    private void DoTheList(bool andMore = false)
    {
        _before = stage.Values;
        var isBack = false;
        List<(string, string)> changes = [];
        foreach (var step in stage.Desk.Card.Steps.Where(step => step.Done != true))
        {
            // "Rear pushrod, until the ride height shows 51.8 mm": he turns it until the number is there.
            const string until = ", until the ride height shows";
            var isScrew = step.Text.EndsWith(until, StringComparison.Ordinal);
            var name = isScrew ? step.Text[..^until.Length] : step.Text;
            var paths = GarageSetups.PathsOf(name, stage.Values);
            foreach (var path in paths) changes.Add((path, isScrew && !path.EndsWith("RideHeight", StringComparison.Ordinal) ? "-20.0 mm" : step.To.Replace("about ", "", StringComparison.Ordinal)));
            isBack |= step.Text.StartsWith("Load ", StringComparison.Ordinal);
            if (paths.Count == 0 && !step.Text.StartsWith("Load ", StringComparison.Ordinal)) Note($"(He does not find \"{step.Text}\" in the garage.)");
        }
        Note($"(He works off the list: {string.Join(", ", stage.Desk.Card.Steps.Select(step => $"{step.Text} {step.To}"))})");
        if (isBack) stage.Load(_first);
        else stage.Change([.. changes]);
        stage.Live(3);
        if (andMore)
        {
            Note("(He also stiffens the rear bar.)");
            stage.Change(("Chassis/Rear/ArbBlades", "4"));
        }
        // LMU shows it only when he drives, so he does.
        if (stage.Race.Info.Sim == Core.Model.Sim.LeMansUltimate) Drive();
    }

    /// <summary>Against the run before, whichever that was. It is his body that says it, and sometimes it is wrong.</summary>
    private string Feeling(out CommandKind button)
    {
        var better = stage.Truth(_before).Seconds - stage.Truth(stage.Values).Seconds + Taste(stage.Values) - Taste(_before);
        if (_random.NextDouble() < Wrong) better = -better;
        button = better > Feels ? CommandKind.BetterThanBefore : better < -Feels ? CommandKind.WorseThanBefore : CommandKind.SameAsBefore;
        return button switch { CommandKind.BetterThanBefore => "Better.", CommandKind.WorseThanBefore => "Worse.", _ => "Feels the same." };
    }
}
