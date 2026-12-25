using Wsr.App.Host;
using Wsr.App.Net;
using Wsr.App.Sound;
using Wsr.App.Windows;
using Wsr.App.Workshop;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Tools;

/// <summary>
/// An order to the workshop from a command line, for us: everything stays in one folder, and the app that runs stays as it is. Started with --workshop, the
/// folder and the order in words. What happens is written into workshop.txt. The AI is the one the driver has chosen, with his key and at his costs.
/// </summary>
internal static class WorkshopTry
{
    /// <returns>0 when a program with the change in it was made.</returns>
    public static int Run(string folder, string ownFolder, string wish)
    {
        Directory.CreateDirectory(folder);
        using var told = new StreamWriter(Path.Combine(folder, "workshop.txt")) { AutoFlush = true };
        var gate = new Lock();
        void Tell(string what)
        {
            lock (gate) told.WriteLine($"{DateTime.Now:HH:mm:ss} {what}");
        }

        using var web = new WinHttpWeb();
        var dataFolder = SetUpHere.DataOf(ownFolder);
        var settings = new SettingsStore(dataFolder).Current.Engineer;
        var secrets = new SecretStore(ownFolder);
        using var costs = new CostBook(folder, () => settings);
        var services = new AiServices(web, new EngineerLogins(secrets, new ChatGptSignIn(web, secrets, static _ => { })), costs, new LocalVoice(static () => new WinRtVoices(), static () => new SapiVoices()));
        using var tools = new BuildTools(web, folder, Program.Commit, Program.Version.ToString(3), static () => false, static () => false, Path.Combine(dataFolder, "settings.json"));
        using var ends = new ManualResetEventSlim();
        WorkshopDesk? desk = null;
        var (before, made) = ("", "");
        desk = new WorkshopDesk(new WorkshopSurroundings
        {
            Brain = () => services.ForTheWorkshop(settings), Spent = () => costs.All.Usd, MaySpend = () => costs.MaySpend, Limit = () => settings.WorkshopLimit, Report = static _ => Task.FromResult(""), Drives = static () => false,
            Take = program =>
            {
                made = program;
                return "";
            },
            Post = work =>
            {
                lock (gate) work();
            },
            Changed = () =>
            {
                var state = desk!.State;
                if ($"{state.Step} {state.Text}" is var now && now != before) Tell($"{before = now}{(state.Cost.Length > 0 ? $" ({state.Cost})" : "")}");
                if (state.Step is WorkshopStep.Idle or WorkshopStep.Asks or WorkshopStep.Rests or WorkshopStep.Ready) ends.Set();
            },
        }, tools, folder, Program.Commit, 0, TimeProvider.System);
        Tell($"wesimracers {Program.FullVersion}, {(desk.Worker.Length > 0 ? desk.Worker : "nobody")} works, {desk.ToFetch} MB to fetch");
        desk.Order(wish, withReport: false);
        if (desk.Worker.Length == 0) return 1;
        ends.Wait();
        if (desk.Said.Length > 0) Tell(desk.Said);
        if (desk.State.Step != WorkshopStep.Ready) return 1;
        // The exchange itself is only on paper: this writes the change down and says where the program is.
        if (desk.State.Powers.Length > 0) Tell($"He would be asked first: the change {desk.State.Powers}.");
        for (var tries = 0; tries < 3 && desk.State.Step == WorkshopStep.Ready && made.Length == 0; tries++)
        {
            ends.Reset();
            lock (gate) desk.Take();
            if (made.Length == 0) ends.Wait();
        }
        Tell(made.Length > 0 ? $"made: {made}" : $"{desk.State.Text} {desk.Said}");
        return made.Length > 0 ? 0 : 1;
    }
}
