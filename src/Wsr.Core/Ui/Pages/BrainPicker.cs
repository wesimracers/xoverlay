using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>A model of an AI company, with what the driver can choose about it.</summary>
/// <param name="Most">The highest effort it knows.</param>
/// <param name="StillUpTo">The highest effort at which its thinking can be switched off, null when it always thinks.</param>
/// <param name="FastTimes">How many times the price is when it runs faster, 0 when it cannot.</param>
public sealed record BrainModel(string Id, string Name, Effort Most, Effort? StillUpTo, float FastTimes);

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
        var service = choice.Provider.Length > 0 || like.Length > 0 ? choice.Provider : now.Service;
        var changed = ui.Choice(title, ref service, Services(app, like, now.Service.Length == 0), help);
        if (changed)
        {
            // Another company has other models, and the start is the same with all of them.
            (choice.Provider, choice.Model, choice.Effort, choice.Still, choice.Fast) = (service, "", Effort.Medium, false, false);
        }
        var models = service is "" or Nobody ? [] : app.Service<IEngineerDesk>().Models(service, quick);
        if (models.Count == 0) return changed;
        var id = choice.Model.Length > 0 ? choice.Model : models[0].Id;
        if (ui.Choice("Model", ref id, [.. models.Select(model => (model.Id, model.Name)), .. models.Any(model => model.Id == id) ? [] : new[] { (id, id) }]))
        {
            (choice.Provider, choice.Model) = (service, id);
            changed = true;
        }
        var chosen = models.FirstOrDefault(model => model.Id == id) ?? new BrainModel(id, id, Effort.High, null, 0);
        if (choice.Effort > chosen.Most) choice.Effort = chosen.Most;
        var effort = choice.Effort.ToString();
        if (ui.Choice("Effort", ref effort, [.. Efforts.Where(one => one.Effort <= chosen.Most).Select(one => (one.Effort.ToString(), one.Name))], "How hard it thinks. More is better and takes longer, and it costs more."))
        {
            choice.Effort = Enum.Parse<Effort>(effort);
            changed = true;
        }
        if (chosen.StillUpTo >= choice.Effort) changed |= ui.Segments("Thinking", ref choice.Still, [(false, "Automatic"), (true, "Off")], "Off: it answers at once, and overlooks more.");
        else ui.Value("Thinking", "Always on");
        if (chosen.FastTimes > 0) changed |= ui.Segments("Speed", ref choice.Fast, [(false, "Normal"), (true, "Fast")], $"Fast: the same answers sooner, for {chosen.FastTimes:0.#} times the price.");
        return changed;
    }

    /// <summary>What it really takes, or how to find out.</summary>
    public static void DrawMeasured(Ui ui, BrainNow now)
    {
        if (now.Service.Length == 0 || ui.Filter.Length > 0) return;
        ui.Paragraph(now.Seconds > 0 ? $"About {now.Seconds:0.0} s and {(now.Cents >= 0.05f ? now.Cents.ToString("0.0") : "less than 0.1")} cents an answer, measured." : "Ask him something, and it says here how long an answer takes and what it costs.", UiTheme.Soft, ui.Small);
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
