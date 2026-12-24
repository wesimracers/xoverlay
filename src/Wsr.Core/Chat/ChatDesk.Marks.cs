using Wsr.Core.Race;

namespace Wsr.Core.Chat;

/// <summary>"Mark that moment": a chapter and a saved replay in OBS, a marker in the Twitch recording.</summary>
public sealed partial class ChatDesk
{
    private const double SamePress = 3, ByItselfEvery = 30, ReplayAfter = 5;
    /// <summary>Megabytes. Below it no replay is saved: a full disk would end the recording of the race.</summary>
    private const double DiskAlmostFull = 5000;
    private string _obsNote = "";
    private double _pressedAt = double.NegativeInfinity;

    // Written by the race thread, except the switch.
    private volatile bool _marksByItself;
    private volatile int _lap = -1, _place;
    private int _epoch = -1;
    private long _lastEvent;
    private double _markedByItselfAt = double.NegativeInfinity;

    private void WatchForMarks(RaceState race)
    {
<<<<<<< HEAD
        if (race.Me >= 0) (_lap, _place) = (race.Frame.PlayerCar.Lap, race.Frame.PlayerCar.ClassPosition);
        // After a restart of the app the race is known again with all that has happened: nothing of it happens now.
        if (!_marksByItself || !race.Session.IsRace || race.Epoch != _epoch)
=======
        if (race.Me >= 0) (_lap, _place) = (race.Frame.PlayerCar.Lap, race.Standings.PlaceOf(race.Me));
        if (!_marksByItself || !race.Session.IsRace)
>>>>>>> b/next
        {
            (_epoch, _lastEvent) = (race.Epoch, race.Events.LastNumber);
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

    /// <param name="what">Empty when the driver pressed the button. Only then he gets a note on the screen.</param>
    private void Mark(string what)
    {
        if (Now - _pressedAt < SamePress) return;
        if (what.Length == 0) _pressedAt = Now;
        var place = _lap < 0 ? "Marked" : _place > 0 ? $"Lap {_lap}, P{_place}" : $"Lap {_lap}";
        var title = what.Length > 0 ? $"{place}: {what}" : place;
        var done = new List<string>();
        Action<string> say = what.Length == 0 ? _world.ShowNotice : _ => { };
        var (twitch, address, password) = (_twitch, _settings.Stream.ObsAddress, _world.Secrets.Read(Obs.Secret) ?? "");
        if (_settings.Chat.TwitchMarks) Start(() => MarkTwitchAsync(twitch, title, Marked, say));
        if (address.Length > 0) Start(() => MarkObsAsync(address, password, title, Marked, say));

        void Marked(string where) => Post(() =>
        {
            done.Add(where);
            say($"Marked: {string.Join(", ", done)}");
        });
    }

    private async Task MarkTwitchAsync(TwitchAccount? twitch, string title, Action<string> marked, Action<string> say)
    {
        const string signIn = "please sign in on the chat page", noAnswer = "it did not answer";
        var trouble = signIn;
        try
        {
            if (twitch?.Allows(TwitchAccount.MarkRight) == true)
            {
                await twitch.CheckAsync(_over.Token).ConfigureAwait(false);
                var (status, _) = await twitch.PostAsync("streams/markers", json =>
                {
                    json.WriteString("user_id", twitch.UserId);
                    json.WriteString("description", title);
                }, _over.Token).ConfigureAwait(false);
                if (status == 200)
                {
                    marked("Twitch");
                    return;
                }
                trouble = status switch { 401 or 403 => signIn, 404 => "you are not live, or do not keep past streams", >= 500 => noAnswer, _ => "it refused" };
            }
        }
        catch (ChatException)
        {
            // The login has ended.
        }
        catch (IOException)
        {
            trouble = noAnswer;
        }
        say($"No mark in Twitch: {trouble}");
    }

    /// <summary>The replay is saved a little later, so that what follows is in it as well.</summary>
    private async Task MarkObsAsync(string address, string password, string title, Action<string> marked, Action<string> say)
    {
        try
        {
            await using var obs = await Obs.OpenAsync(_world.Web, address, password, _world.Time, _over.Token).ConfigureAwait(false);
            var chapter = (await obs.AskAsync("CreateRecordChapter", _over.Token, "chapterName", title).ConfigureAwait(false)).Done;
            if (chapter) marked("OBS chapter");
            if (!await Line.SleepAsync(ReplayAfter, _world.Time, _over.Token).ConfigureAwait(false)) return;
            if ((await obs.AskAsync("GetStats", _over.Token).ConfigureAwait(false)).Answer.Number("availableDiskSpace") < DiskAlmostFull) say("No replay saved: the disk is almost full");
            else if ((await obs.AskAsync("SaveReplayBuffer", _over.Token).ConfigureAwait(false)).Done) marked("OBS replay");
            else if (!chapter) say("No mark in OBS: it neither records nor keeps a replay");
        }
        catch (Exception error) when (error is IOException or ChatException)
        {
            say("No mark in OBS: it did not answer");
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
