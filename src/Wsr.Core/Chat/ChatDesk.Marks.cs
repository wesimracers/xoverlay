using Wsr.Core.Race;

namespace Wsr.Core.Chat;

/// <summary>"Mark that moment": a chapter and a saved replay in OBS, a marker in the Twitch recording.</summary>
public sealed partial class ChatDesk
{
    private const double SamePress = 3, ByItselfEvery = 30, ReplayAfter = 5;
    private string _obsNote = "";
    private double _markedAt = double.NegativeInfinity;

    // Written by the race thread, except the switch.
    private volatile bool _marksByItself;
    private volatile int _lap = -1, _place;
    private long _lastEvent;
    private double _markedByItselfAt = double.NegativeInfinity;

    private void WatchForMarks(RaceState race)
    {
        if (race.Me >= 0) (_lap, _place) = (race.Frame.PlayerCar.Lap, race.Frame.PlayerCar.ClassPosition);
        if (!_marksByItself || !race.Session.IsRace)
        {
            _lastEvent = race.Events.LastNumber;
            return;
        }
        while (race.Events.TryNext(ref _lastEvent, out var happened))
        {
            var what = happened.Car >= 0 && happened.Car != race.Me ? "" : happened.Kind switch
            {
                RaceEventKind.GreenFlag => "start",
                RaceEventKind.PositionGained => "place gained",
                RaceEventKind.PositionLost => "place lost",
                RaceEventKind.IncidentPoints => "contact or off track",
                RaceEventKind.PlayerFinished => "finish",
                _ => "",
            };
            if (what.Length == 0 || race.Now - _markedByItselfAt < ByItselfEvery) continue;
            _markedByItselfAt = race.Now;
            Post(() => Mark(what));
        }
    }

    private void Mark(string what)
    {
        var (address, password) = (_settings.Stream.ObsAddress, _world.Secrets.Read(Obs.Secret) ?? "");
        var twitch = _settings.Chat.TwitchMarks && _twitch?.Allows(TwitchAccount.MarkRight) == true ? _twitch : null;
        if (Now - _markedAt < SamePress || (address.Length == 0 && twitch is null)) return;
        _markedAt = Now;
        var place = _lap < 0 ? "Marked" : _place > 0 ? $"Lap {_lap}, P{_place}" : $"Lap {_lap}";
        var title = what.Length > 0 ? $"{place}: {what}" : place;
        var done = new List<string>();
        if (twitch is not null) Start(() => MarkTwitchAsync(twitch, title, done));
        if (address.Length > 0) Start(() => MarkObsAsync(address, password, title, done));
    }

    private void Marked(List<string> done, string where) => Post(() =>
    {
        done.Add(where);
        _world.ShowNotice($"Marked: {string.Join(", ", done)}");
    });

    private async Task MarkTwitchAsync(TwitchAccount twitch, string title, List<string> done)
    {
        var status = 0;
        try
        {
            if (twitch.UserId.Length == 0) await twitch.CheckAsync(_over.Token).ConfigureAwait(false);
            (status, _) = await twitch.PostAsync("streams/markers", json =>
            {
                json.WriteString("user_id", twitch.UserId);
                json.WriteString("description", title);
            }, _over.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ChatException)
        {
        }
        if (status == 200) Marked(done, "Twitch");
        else _world.ShowNotice(status == 404 ? "No mark in Twitch: you are not live, or do not keep past streams" : "No mark in Twitch: it did not answer");
    }

    /// <summary>The replay is saved a little later, so that what follows is in it as well.</summary>
    private async Task MarkObsAsync(string address, string password, string title, List<string> done)
    {
        try
        {
            await using var obs = await Obs.OpenAsync(_world.Web, address, password, _world.Time, _over.Token).ConfigureAwait(false);
            var chapter = (await obs.AskAsync("CreateRecordChapter", _over.Token, "chapterName", title).ConfigureAwait(false)).Done;
            if (chapter) Marked(done, "OBS chapter");
            if (!await Line.SleepAsync(ReplayAfter, _world.Time, _over.Token).ConfigureAwait(false)) return;
            if ((await obs.AskAsync("SaveReplayBuffer", _over.Token).ConfigureAwait(false)).Done) Marked(done, "OBS replay");
            else if (!chapter) _world.ShowNotice("No mark in OBS: it neither records nor keeps a replay");
        }
        catch (Exception error) when (error is IOException or ChatException)
        {
            _world.ShowNotice("No mark in OBS: it did not answer");
            Post(() => (_obsNote, _hurry) = (error is ChatException ? error.Message : "The connection to OBS broke.", true));
        }
    }

    public void TestObs() => Post(() =>
    {
        var (address, password) = (_settings.Stream.ObsAddress, _world.Secrets.Read(Obs.Secret) ?? "");
        (_obsNote, _hurry) = ("Asking OBS.", true);
        Start(async () =>
        {
            string answer;
            try
            {
                await using var obs = await Obs.OpenAsync(_world.Web, address, password, _world.Time, _over.Token).ConfigureAwait(false);
                answer = await obs.DescribeAsync(_over.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or ChatException)
            {
                answer = error is ChatException ? error.Message : "OBS does not answer.";
            }
            Post(() => (_obsNote, _hurry) = (answer, true));
        });
    });
}
