using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>A model of an AI company, with what the driver can choose about it.</summary>
/// <param name="Most">The highest effort it knows.</param>
/// <param name="StillUpTo">The highest effort at which its thinking can be switched off, null when it always thinks.</param>
/// <param name="FastTimes">How many times the price is when it runs faster, 0 when it cannot.</param>
/// <param name="Hurries">It always thinks, but keeps it short when it is asked to.</param>
public sealed record BrainModel(string Id, string Name, Effort Most, Effort? StillUpTo, float FastTimes, bool Hurries = false);

/// <summary>Who thinks with the present choices and keys.</summary>
/// <param name="Seconds">From letting go of the button to his first word, measured. 0 = he has not answered yet.</param>
/// <param name="Cents">What one answer cost, measured.</param>
public sealed record BrainNow(string Service = "", string Model = "", float Seconds = 0, float Cents = 0);

/// <summary>Which AI thinks and how: the company, its model, effort, thinking and speed. Only what the model knows is offered.</summary>
internal static class BrainPicker
{
    private const string Plan = "openai-plan", Nobody = "none";

    private static readonly (Effort Effort, string Name)[] Efforts = [(Effort.Low, "Low"), (Effort.Medium, "Medium"), (Effort.High, "High"), (Effort.ExtraHigh, "Extra high"), (Effort.Max, "Max")];

    /// <param name="now">Who does it as long as nothing is chosen.</param>
    /// <param name="like">The first entry of the list, for "the same as": then nothing else is shown. Empty = there is none.</param>
    /// <param name="quick">Only while he drives.</param>
    public static bool Draw(Ui ui, IAppModel app, string title, string help, BrainChoice choice, BrainNow now, string like = "", bool quick = false)
    {
        using var scope = ui.Scope(title);
        // An old file names only a company for the car.
        var at = quick && choice is { Provider.Length: > 0, Model.Length: 0 } ? ForTheCar(app, choice.Provider)
            : new BrainChoice { Provider = choice.Provider, Model = choice.Model, Effort = choice.Effort, Still = choice.Still, Fast = choice.Fast };
        var changed = Draw(ui, app, title, help, ref at, now, like, quick);
        if (changed) (choice.Provider, choice.Model, choice.Effort, choice.Still, choice.Fast) = (at.Provider, at.Model, at.Effort, at.Still, at.Fast);
        return changed;
    }

    private static bool Draw(Ui ui, IAppModel app, string title, string help, ref BrainChoice at, BrainNow now, string like, bool quick)
    {
        var service = at.Provider.Length > 0 || like.Length > 0 ? at.Provider : now.Service;
        var changed = ui.Choice(title, ref service, Services(app, like, now.Service.Length == 0), help);
        // Another company has other models, and the start is the same with all of them.
        if (changed) at = quick ? ForTheCar(app, service) : new BrainChoice { Provider = service };
        var models = service is "" or Nobody ? [] : app.Service<IEngineerDesk>().Models(service, quick);
        if (models.Count == 0) return changed;
        var id = at.Model.Length > 0 ? at.Model : models[0].Id;
        if (ui.Choice("Model", ref id, [.. models.Select(model => (model.Id, model.Name)), .. models.Any(model => model.Id == id) ? [] : new[] { (id, id) }]))
        {
            (at.Provider, at.Model) = (service, id);
            changed = true;
        }
        var chosen = models.FirstOrDefault(model => model.Id == id) ?? new BrainModel(id, id, Effort.High, null, 0);
        if (at.Effort > chosen.Most) at.Effort = chosen.Most;
        var effort = at.Effort.ToString();
        if (ui.Choice("Effort", ref effort, [.. Efforts.Where(one => one.Effort <= chosen.Most).Select(one => (one.Effort.ToString(), one.Name))], "How hard it thinks. More is better and takes longer, and it costs more."))
        {
            at.Effort = Enum.Parse<Effort>(effort);
            changed = true;
        }
        if (chosen.StillUpTo >= at.Effort) changed |= ui.Segments("Thinking", ref at.Still, [(false, "Automatic"), (true, "Off")], "Off: it answers at once, and overlooks more.");
        else if (chosen.Hurries) changed |= ui.Segments("Thinking", ref at.Still, [(false, "Automatic"), (true, "Little")], $"{chosen.Name} always thinks. Little: it answers sooner, and overlooks more.");
        else ui.Value("Thinking", "Always on");
        if (chosen.FastTimes > 0) changed |= ui.Segments("Speed", ref at.Fast, [(false, "Normal"), (true, "Fast")], $"Fast: the same answers sooner, for {chosen.FastTimes:0.#} times the price.");
        // Whoever looks for it shall find out where it is.
        else if (string.Join(" and ", models.Where(model => model.FastTimes > 0).Select(model => model.Name)) is { Length: > 0 } fast) ui.Value("Speed", "Normal", help: $"Only {fast} can run faster, for more money.");
        return changed;
    }

    /// <summary>The start of another AI while he drives: the quickest model of this company, and it answers without thinking first where it can.</summary>
    public static BrainChoice ForTheCar(IAppModel app, string service) => service is not ("" or Nobody) && app.Service<IEngineerDesk>().Models(service, quick: true) is [var first, ..]
        ? new BrainChoice { Provider = service, Model = first.Id, Effort = Effort.Low, Still = first.StillUpTo >= Effort.Low || first.Hurries } : new BrainChoice { Provider = service };

    /// <summary>What it really takes, or how to find out.</summary>
    public static void DrawMeasured(Ui ui, BrainNow now)
    {
        // Seconds: whoever drives has forgotten his question by then.
        const float tooLong = 4;
        if (now.Service.Length == 0 || ui.Filter.Length > 0) return;
        ui.Paragraph(now.Seconds > 0 ? $"About {now.Seconds:0.0} s and {(now.Cents >= 0.05f ? now.Cents.ToString("0.0") : "less than 0.1")} cents an answer, measured." : "Ask him something, and it says here how long an answer takes and what it costs.", UiTheme.Soft, ui.Small);
        if (now.Seconds > tooLong) ui.Paragraph("Too long at the wheel? Less effort and less thinking make him quicker, or another AI while you drive.", UiTheme.Soft, ui.Small);
    }

    /// <summary>Those he can use come first.</summary>
    private static List<(string, string)> Services(IAppModel app, string like, bool nobodyThere)
    {
        var secrets = app.Service<ISecretStore>();
        List<(string, string)> offers = like.Length > 0 ? [("", like)] : nobodyThere ? [("", "Choose")] : [];
        if (app.Service<IPlanSignIn>().SignedIn) offers.Add((Plan, "ChatGPT plan"));
        foreach (var service in AiService.All.OrderBy(service => secrets.Has(service.Id) ? 0 : 1)) offers.Add((service.Id, secrets.Has(service.Id) ? service.Name : $"{service.Name} (needs a key)"));
        if (like.Length == 0) offers.Add((Nobody, "Nobody: fixed sentences"));
        return offers;
    }
}
