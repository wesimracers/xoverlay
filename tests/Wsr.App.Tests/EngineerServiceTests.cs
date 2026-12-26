using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Wsr.App.Host;
using Wsr.App.Sound;
using Wsr.Core.Buttons;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The engineer as a part of the app: what lives when, what he shows, and what the settings page gets to know.</summary>
public sealed class EngineerServiceTests
{
    private const string Key = "sk-only-for-tests-0123456789";

    [Fact]
    public void Switched_off_he_owns_nothing()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.On = false);
        for (var second = 0; second < 3; second++) room.Service.Check();
        Assert.False(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "fuel")));
        room.Service.SayHello();
        Assert.Equal((ServiceState.Off, false), (room.Service.State, room.Service.IsBusy));
        Assert.Equal((0, 0, 0, 0, 0), (room.Race.Asked, room.Race.Follows, room.Voice.Asked, room.Sound.Opened, room.Web.Calls.Count));
    }

    /// <summary>A button that does nothing looks broken. He says nothing, because he is off, but the driver reads why: on the card in the car, beside the clock without a game.</summary>
    [Fact]
    public void Whoever_wants_to_talk_with_him_while_he_is_off_is_told_that_he_is_off()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.On = false);
        Assert.True(room.Press());
        room.Until(() => room.Screen.Card.Text == "Your engineer is off. Switch him on on his page.", "the card says why");
        Assert.Equal(["Your engineer is off. Switch him on on his page."], room.Told);
        Assert.Equal((0, 0), (room.Voice.Spoken.Count, room.Sound.Opened));
    }

    [Fact]
    public void Until_the_note_is_read_he_is_there_but_silent()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.WarningAccepted = 0);
        Assert.Equal(Health.Attention, room.Service.State.Health);
        Assert.True(room.Press());
        room.Until(() => room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the card says what to do");
        Assert.Contains("read the note", Assert.Single(room.Told), StringComparison.Ordinal);
        Assert.Equal((0, 0, 0), (room.Race.Follows, room.Sound.Opened, room.Voice.Spoken.Count));

        // On the settings page he may be heard all the same: the driver asks for it.
        room.Service.SayHello();
        room.Until(() => room.Voice.Spoken.Count == 1, "hello");

        room.Until(() => !room.Service.IsBusy, "the end of it");
        room.Press();
        room.Until(() => room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the hint again");
        room.Apply(settings => settings.Engineer.WarningAccepted = EngineerPage.WarningVersion);
        Assert.Equal((1, Health.Good), (room.Race.Follows, room.Service.State.Health));
        room.Until(() => !room.Screen.Card.Text.Contains("read the note", StringComparison.Ordinal), "the hint has done its work");
    }

    [Fact]
    public void Nobody_can_hear_the_driver_so_he_says_that_and_the_card_tells_what_is_missing()
    {
        using var room = new EngineerRoom();
        room.Apply();
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.Talk)));
        // While he still holds the button: he would tell his question to nobody.
        room.Until(() => room.Voice.Spoken.Count == 1, "one sentence");
        room.Service.Handle(new AppCommand(CommandKind.Talk, Released: true));
        room.Until(() => !room.Service.IsBusy, "the end of it");
        Assert.Contains("can't hear you", room.Voice.Spoken.Single(), StringComparison.Ordinal);
        Assert.Contains("needs his free ears", room.Service.Talk.Trouble, StringComparison.Ordinal);
        room.Until(() => room.Screen.Card.Text.Contains("needs his free ears (page Engineer) or a key", StringComparison.Ordinal), "the reason on the card");
        Assert.Equal((0, 0), (room.Sound.Microphones, room.Web.Calls.Count));
    }

    [Fact]
    public void A_race_is_asked_with_a_button_and_answered_in_the_voice_of_Windows()
    {
        using var room = new EngineerRoom(isLive: true);
        room.Apply();
        room.Until(() => room.Race.State is { Live: true, Me: >= 0 } && room.Race.Frames > 30, "the race runs");
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "position")));
        room.Until(() => room.Voice.Spoken.Any(text => text.Contains("P ", StringComparison.Ordinal) || text.Contains("lead", StringComparison.OrdinalIgnoreCase)), "his place");
        room.Until(() => room.Screen.Card is { Speaker: "ENGINEER", Text.Length: > 0 }, "the same on the card");
        room.Until(() => !room.Service.IsBusy, "silence");
        // What it rests on.
        room.Service.Handle(new AppCommand(CommandKind.ProveIt));
        room.Until(() => room.Screen.Card.Proof.Count > 0, "the proof");
        Assert.Empty(room.Race.Faults);
    }

    [Fact]
    public void A_question_before_any_game_has_run_gets_an_honest_word()
    {
        using var room = new EngineerRoom();
        room.Apply();
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.QuickAsk, "fuel")));
        room.Until(() => room.Voice.Spoken.Count == 1, "a word");
        Assert.StartsWith("I hear you. No game is running", room.Voice.Spoken.Single(), StringComparison.Ordinal);
    }

    /// <summary>The whole way through the app: button, microphone, somebody who hears him, the race thread, a voice.</summary>
    [Theory]
    [InlineData(false, "Radio check.", "Loud and clear.")]
    [InlineData(false, "How much fuel do we have?", "No game is running")]
    [InlineData(true, "What's my position?", "P ")]
    public void What_he_says_with_the_button_held_is_answered_without_a_brain(bool isLive, string said, string answer)
    {
        using var room = Hearing(isLive, said);
        room.Press(held: 500);
        room.Until(() => room.Voice.Spoken.Any(text => text.Contains(answer, StringComparison.Ordinal)), "his answer");
        room.Until(() => room.Screen.Card.Text.Length > 0, "the same on the card");
        // And on his page, which shows it without a game too.
        room.Until(() => room.Service.Talk is { Heard.Length: > 0, Answer.Length: > 0 }, "both on his page");
        Assert.Equal((said, ""), (room.Service.Talk.Heard, room.Service.Talk.Trouble));
        Assert.True(room.Shown > 0);
        Assert.DoesNotContain(room.Web.Calls, call => call.Address.EndsWith("/responses", StringComparison.Ordinal));
    }

    /// <summary>He sits before the page and only wants to know whether it works.</summary>
    [Fact]
    public void Whoever_only_tries_whether_he_is_heard_is_told_that_he_is()
    {
        using var room = Hearing(isLive: false, "One, two, three.");
        room.Apply(settings => (settings.Engineer.QuickBrain.Provider, settings.Engineer.DeepBrain.Provider) = ("none", "none"));
        room.Press(held: 500);
        room.Until(() => room.Voice.Spoken.Any(text => text.StartsWith("I hear you", StringComparison.Ordinal)), "his answer");
        Assert.Equal("One, two, three.", room.Service.Talk.Heard);
    }

    [Fact]
    public void A_harder_question_goes_to_the_brain_and_the_app_fills_in_its_number()
    {
        using var room = Hearing(isLive: true, "Is it worth it to push harder than now?");
        room.Web.On("https://api.grok.com/v1/responses", _ => FakeWeb.Reply(200, """
            data: {"type":"response.output_text.delta","delta":"No. You are on lap {session.lap} and nobody ","output_index":0}

            data: {"type":"response.output_text.delta","delta":"is near.","output_index":0}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","id":"m","role":"assistant","content":[{"type":"output_text","text":"No. You are on lap {session.lap} and nobody is near."}]}],"usage":{"input_tokens":50,"output_tokens":9,"total_tokens":59}}}


            """));
        room.Press(held: 500);
        // "No." is heard at once, and the rest as soon as it stands.
        room.Until(() => room.Voice.Spoken.Any(text => text.StartsWith("You are on lap ", StringComparison.Ordinal)), "his answer");
        Assert.Contains("No.", room.Voice.Spoken);
        Assert.DoesNotContain(room.Voice.Spoken, text => text.Contains('{'));
        Assert.Contains("Is it worth it to push harder than now?", FakeWeb.BodyOf(room.Web.Calls.Single(call => call.Address.EndsWith("/responses", StringComparison.Ordinal))), StringComparison.Ordinal);
    }

    /// <summary>xAI hears and thinks, Windows speaks.</summary>
    /// <param name="said">What is understood at each press of the button.</param>
    private static EngineerRoom Hearing(bool isLive, params string[] said)
    {
        var room = new EngineerRoom(isLive);
        room.Secrets.Write("xai", Key);
        room.Web.On("https://api.grok.com/v1/models/", 200, "{}");
        foreach (var text in said)
        {
            var ears = room.Web.Live("wss://api.grok.com/v1/stt");
            ears.Arrive("""{"type":"transcript.created"}""");
            ears.Arrive($$"""{"type":"transcript.done","text":"{{text}}","duration":0.5}""");
        }
        room.Apply(settings => settings.Engineer.Voice.Provider = "windows");
        return room;
    }

    [Fact]
    public void Switched_off_in_the_middle_of_a_sentence_he_is_silent_and_everything_is_gone()
    {
        using var room = new EngineerRoom(isLive: true) { Voice = { SecondsPerWord = 1 } };
        room.Apply();
        room.Service.SayHello();
        room.Until(() => room.Sound.IsLoud, "he speaks");
        room.Apply(settings => settings.Engineer.On = false);
        Assert.Equal((ServiceState.Off, false), (room.Service.State, room.Service.IsBusy));
        Thread.Sleep(250);
        room.Sound.Listen();
        Thread.Sleep(150);
        Assert.False(room.Sound.IsLoud);
        Assert.Null(room.Race.Follower);
        Assert.Equal((EngineerCard.Empty, "", PointedCar.None), (room.Screen.Card, room.Screen.Tap, room.Screen.Pointed));
    }

    [Fact]
    public void Louder_or_more_talkative_he_goes_on_with_his_sentence_but_another_language_ends_it()
    {
        using var room = new EngineerRoom { Voice = { SecondsPerWord = 0.5 } };
        room.Apply();
        room.Service.SayHello();
        room.Until(() => room.Sound.IsLoud, "he speaks");
        room.Apply(settings => (settings.Engineer.Volume, settings.Engineer.TalkLevel, settings.Engineer.SessionLimit) = (0.5f, TalkLevel.Quiet, 1));
        room.Service.Check();
        Thread.Sleep(100);
        Assert.True(room.Service.IsBusy);
        room.Apply(settings => settings.Engineer.Language = "pt-BR");
        room.Until(() => !room.Service.IsBusy, "the end of it", most: 0.4);
    }

    /// <summary>What a brain was told about it is in the talk that goes along with every question. So another talk begins, and the old one ends like with any other change of who may know what.</summary>
    [Fact]
    public void Whoever_forbids_a_bought_lap_again_ends_the_talk_about_it()
    {
        using var room = new EngineerRoom { Voice = { SecondsPerWord = 0.5 } };
        room.Apply(settings => settings.Race.Target.BoughtAllowed = true);
        room.Service.SayHello();
        room.Until(() => room.Sound.IsLoud, "he speaks");
        room.Apply(settings => settings.Race.Target.BoughtAllowed = false);
        room.Until(() => !room.Service.IsBusy, "the end of it", most: 0.4);
    }

    [Fact]
    public void The_free_ears_count_from_the_second_on_in_which_they_are_there()
    {
        using var room = new EngineerRoom();
        byte[] file = [1, 2, 3];
        room.Web.On("https://ears.example/model", _ => new WebAnswer(200, [], new MemoryStream(file)));
        using var store = new EarsStore(room.Web, Path.Combine(room.Folder, "ears"), [new("https://ears.example/model", new("model", file.Length, Convert.ToHexString(SHA256.HashData(file))))], TimeProvider.System);
        room.Ears = new LocalEars(store, _ => throw new NotSupportedException(), () => "", TimeProvider.System);
        room.Apply(settings => TalkButton.Set(settings.Buttons, "Key:F9"));
        Assert.Equal(("", false), (room.Service.Crew.Ears, room.Service.ListensHere));

        store.Get();
        room.Until(() => store.IsReady, "the download");
        room.Service.Check();
        Assert.Equal(("This PC", true), (room.Service.Crew.Ears, room.Service.ListensHere));
        Assert.Equal("Speaks with a Windows voice and hears you on this PC, without an AI", room.Service.State.Text);
        // What he dictates for the chat is written down here too, and nothing is put right in it.
        Assert.Equal((LocalEars.Id, false), (room.Service.EarsFor(room.Settings.Engineer)!.Value.Ears.Provider, room.Service.EarsFor(room.Settings.Engineer)!.Value.Ears is LocalEars));

        store.Remove();
        room.Service.Check();
        Assert.Equal(("", false), (room.Service.Crew.Ears, room.Service.ListensHere));
    }

    [Fact]
    public void A_key_counts_from_the_next_second_on_and_is_never_written_down()
    {
        var log = new ConcurrentQueue<string>();
        void Read(string line) => log.Enqueue(line);
        Log.Written += Read;
        try
        {
            using var room = new EngineerRoom();
            room.Apply(settings => TalkButton.Set(settings.Buttons, "Key:F9"));
            Assert.Equal(("Windows voice", "", ""), (room.Service.Crew.Voice, room.Service.Crew.Ears, room.Service.Crew.Deep));
            Assert.Contains("To hear you he needs his free ears", room.Service.State.Text, StringComparison.Ordinal);

            room.Secrets.Write("openai", Key);
            room.Service.Check();
            Assert.Equal(("Windows voice", "ChatGPT", "ChatGPT", ""), (room.Service.Crew.Voice, room.Service.Crew.Ears, room.Service.Crew.Deep, room.Service.Crew.Missing));
            Assert.Contains("thinks with ChatGPT", room.Service.State.Text, StringComparison.Ordinal);
            Assert.NotNull(room.Service.EarsFor(room.Settings.Engineer));

            room.Web.On("https://api.openai.com/", 401, $$$"""{"error":{"code":"invalid_api_key","message":"Incorrect API key provided: {{{Key}}}."}}""");
            room.Service.TryKey("openai");
            room.Until(() => room.Service.KeyNote("openai").Contains("not accept", StringComparison.Ordinal), "the answer of the service");
            room.Web.On("https://api.openai.com/", 200, """{"data":[{"id":"gpt-6-luna"}]}""");
            room.Service.TryKey("openai");
            room.Until(() => room.Service.KeyNote("openai") == "The key works.", "the good answer");

            room.Secrets.Write("openai", null);
            room.Service.Check();
            Assert.Equal("", room.Service.Crew.Deep);
            Assert.DoesNotContain(log, line => line.Contains(Key, StringComparison.Ordinal));
            Assert.DoesNotContain(Key, room.Service.KeyNote("openai") + room.Service.State.Text, StringComparison.Ordinal);
        }
        finally
        {
            Log.Written -= Read;
        }
    }

    /// <summary>Half of it is done, and he would wait for an answer that cannot come: Home has to say what is missing.</summary>
    [Fact]
    public void Without_a_button_to_talk_with_or_with_a_brain_that_is_deaf_his_state_says_so()
    {
        using var room = new EngineerRoom();
        room.Secrets.Write("anthropic", Key);
        room.Apply();
        Assert.Equal(Health.Attention, room.Service.State.Health);
        Assert.StartsWith("Speaks with a Windows voice and thinks with Claude, but he cannot hear you. To hear you he needs his free ears", room.Service.State.Text, StringComparison.Ordinal);
        room.Secrets.Write("xai", Key);
        room.Service.Check();
        Assert.Equal((Health.Attention, "Speaks with a Windows voice. He can hear you, but you have no button to talk with him yet: choose one on his page."), (room.Service.State.Health, room.Service.State.Text));
        room.Apply(settings => TalkButton.Set(settings.Buttons, "Key:F9"));
        Assert.Equal(Health.Good, room.Service.State.Health);
    }

    [Fact]
    public void His_page_names_the_microphone_and_the_bar_moves_only_while_the_button_is_held()
    {
        using var room = Hearing(isLive: false, "Radio check.");
        IEngineerDesk desk = room.Service;
        room.Until(() => desk.Microphone is { Length: > 0 }, "its name");
        Assert.Equal(0, desk.Loudness);
        room.Service.Handle(new AppCommand(CommandKind.Talk));
        room.Until(() => room.Service.Talk.Phase == TalkPhase.Listening, "he listens");
        // Longer than a touch.
        Thread.Sleep(400);
        room.Service.Handle(new AppCommand(CommandKind.Talk, Released: true));
        room.Until(() => !room.Voice.Spoken.IsEmpty && !room.Service.IsBusy, "his answer");
        Assert.Equal((0, TalkPhase.Silent), (desk.Loudness, room.Service.Talk.Phase));
    }

    /// <summary>He is heard and gets his answer, but no sound: the page has to say so, or he would try the button again and again.</summary>
    [Fact]
    public void Without_a_voice_in_Windows_his_page_knows_that_nobody_hears_the_answer()
    {
        const string missing = "Windows has no voice for this language.";
        using var room = Hearing(isLive: false, "How is my fuel?", "Radio check.");
        IEngineerDesk desk = room.Service;
        room.Voice.Missing = missing;
        room.Press(held: 500);
        room.Until(() => room.Service.Talk.Answer.Length > 0 && desk.Mute.Length > 0, "the reason");
        Assert.Equal(("How is my fuel?", missing), (room.Service.Talk.Heard, desk.Mute));
        Assert.Equal((Health.Attention, missing), (room.Service.State.Health, room.Service.State.Text));

        // He has added one.
        room.Voice.Missing = "";
        room.Press(held: 500);
        room.Until(() => !room.Voice.Spoken.IsEmpty && desk.Mute.Length == 0, "his voice");
    }

    [Fact]
    public void A_voice_that_was_chosen_and_has_no_key_is_told_and_Windows_speaks()
    {
        using var room = new EngineerRoom();
        room.Apply(settings => settings.Engineer.Voice.Provider = "xai");
        Assert.Equal(Health.Attention, room.Service.State.Health);
        Assert.Contains("Until then Windows speaks", room.Service.State.Text, StringComparison.Ordinal);
        room.Service.SayHello();
        room.Until(() => room.Voice.Spoken.Count == 1, "Windows speaks");
    }

    /// <summary>While its microphone is open Windows plays everything in the quality of a telephone, and he would look for the fault in the game.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Bluetooth_headset_is_named_also_when_Windows_has_chosen_it(bool isBluetooth)
    {
        using var room = new EngineerRoom { Sound = { IsBluetooth = isBluetooth } };
        room.Apply();
        room.Until(() => room.Service.Microphones.Count > 0, "the microphones");
        Assert.Equal(isBluetooth, room.Service.MicrophoneNote.Contains("Bluetooth", StringComparison.Ordinal));
        room.Apply(settings => settings.Engineer.Microphone = "a headset that is not plugged in");
        Assert.Equal(isBluetooth, room.Service.MicrophoneNote.Length > 0);
    }

    [Fact]
    public void Signing_in_opens_the_browser_and_can_be_begun_again()
    {
        using var room = new EngineerRoom();
        IPlanSignIn plan = room.Logins;
        Assert.Equal((false, ""), (plan.SignedIn, plan.Note));
        plan.Begin();
        room.Until(() => room.Opened.Count == 1, "the browser");
        Assert.StartsWith("https://auth.openai.com/", room.Opened.First(), StringComparison.Ordinal);
        Assert.Contains("browser", plan.Note, StringComparison.Ordinal);
        plan.Begin();
        room.Until(() => room.Opened.Count == 2, "the browser again");
        plan.SignOut();
        room.Until(() => plan.Note.Length == 0, "nothing was signed in");
        Assert.False(room.Service.Crew.Quick.Length > 0);
    }

    // ---- the garage ----

    [Fact]
    public void In_the_garage_the_buttons_for_tests_answer_him_and_the_card_says_what_they_mean()
    {
        using var room = new EngineerRoom(isLive: true, inGarage: true);
        foreach (var command in (CommandKind[])[CommandKind.BetterThanBefore, CommandKind.SameAsBefore, CommandKind.WorseThanBefore, CommandKind.NextTestStep])
            room.Settings.Buttons.Always.Add(new Mapping { Input = $"Joy:wheel:{command}", Action = new() { Kind = ActionKind.App, Command = new AppCommand(command).ToString() } });
        // Before he asks something they are for the setup lab.
        room.Apply();
        Assert.False(room.Service.Handle(new AppCommand(CommandKind.BetterThanBefore)));
        // "How does the car feel?" He has driven some laps.
        room.Until(() => room.Screen.Card is { Keys: [("Feels better", "The front"), ("Feels worse", "The rear"), ("Feels the same", "It is fine")] }, "what the buttons mean", most: 25);
        room.Until(() => room.Voice.Spoken.Any(text => text.EndsWith('?')), "his question");
        room.Until(() => !room.Service.IsBusy, "silence");
        Assert.True(room.Service.Handle(new AppCommand(CommandKind.BetterThanBefore)));
        room.Until(() => room.Voice.Spoken.Any(text => text.StartsWith("Before or after", StringComparison.Ordinal)), "the next question");
        room.Until(() => room.Screen.Card is { Keys: [("Feels better", "Before"), ("Feels worse", "After"), ("Next test step", "I cannot tell")] }, "what the buttons mean now");
        room.Until(() => !room.Service.IsBusy, "silence again");
        room.Service.Handle(new AppCommand(CommandKind.Dismiss));
        room.Until(() => room.Screen.Card.Keys.Count == 0, "no question any more");
        Assert.False(room.Service.Handle(new AppCommand(CommandKind.BetterThanBefore)));
        Assert.Empty(room.Race.Faults);
    }

    private static SessionRecord Practice(string folder)
    {
        var session = new SessionRecord { Id = "261224-101500", At = DateTimeOffset.Now.AddMinutes(-40), Minutes = 35, Sim = Sim.IRacing, Kind = SessionKind.Practice, Track = "Demo Park", TrackKey = "demo", Car = "Demo GT3", CarPath = "demogt3", Laps = 14, BestLap = 109.6f, Numbers = ["Demo Park/261224-101500.json"] };
        Directory.CreateDirectory(Path.Combine(folder, "summaries", "Demo Park"));
        File.WriteAllText(Path.Combine(folder, "summaries", session.Numbers[0]), """{"pace":{"bestSeconds":109.6,"typicalSeconds":110.4,"spreadSeconds":0.4,"bestSectorsTogetherSeconds":109.2,"fuelPerLapLitres":3.02},"corners":[{"fraction":0.4,"place":"turn 5","passes":12,"typicalLossSeconds":0.21}]}""");
        return session;
    }

    [Fact]
    public void After_a_session_a_text_stands_beside_its_numbers_also_without_the_engineer_and_never_while_he_drives()
    {
        using var room = new EngineerRoom { Drives = true };
        var text = Path.Combine(room.Folder, "summaries", "Demo Park", "261224-101500.txt");
        room.Memory.History.Add(Practice(room.Folder));
        room.Apply(settings => settings.Engineer.On = false);
        room.Service.Check();
        Assert.False(File.Exists(text));
        room.Drives = false;
        room.Until(() =>
        {
            room.Service.Check();
            return File.Exists(text);
        }, "the text");
        Assert.Contains("Against your own best, a usual lap loses most in turn 5: 0.2 s.", File.ReadAllText(text), StringComparison.Ordinal);
        Assert.Empty(room.Web.Calls);
    }

    [Fact]
    public void A_question_about_an_old_session_is_answered_by_the_brain_with_its_numbers()
    {
        using var room = new EngineerRoom();
        room.Web.On("https://api.grok.com/v1/models/", 200, "{}");
        room.Web.On("https://api.grok.com/v1/responses", _ => FakeWeb.Reply(200, """
            data: {"type":"response.output_text.delta","delta":"Your best was {pace.best_time}.","output_index":0}

            data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","id":"m","role":"assistant","content":[{"type":"output_text","text":"Your best was {pace.best_time}."}]}],"usage":{"input_tokens":50,"output_tokens":9,"total_tokens":59}}}


            """));
        IRaceQuestions desk = room.Service;
        var session = Practice(room.Folder);
        room.Memory.History.Add(session);
        Assert.StartsWith("Switch your engineer on", desk.Missing, StringComparison.Ordinal);
        room.Apply();
        Assert.StartsWith("With a key", desk.Missing, StringComparison.Ordinal);
        desk.Ask(session, "How quick was I?");
        Assert.Empty(desk.About(session.Id));
        room.Secrets.Write("xai", Key);
        room.Service.Check();
        Assert.Equal("", desk.Missing);
        desk.Ask(session, "How quick was I?");
        room.Until(() => desk.About(session.Id) is [{ Answer.Length: > 0 }], "his answer");
        Assert.Equal(new RaceAnswer("How quick was I?", "Your best was 1:49.6."), desk.About(session.Id)[0]);
        room.Drives = true;
        Assert.StartsWith("He answers when", desk.Missing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "", "Your spending limit is reached. Your ChatGPT plan, fixed sentences and the Windows voice go on.")]
    [InlineData(false, "Your spending limit is reached, so he cannot answer questions now.", "Your spending limit is reached. Fixed sentences and the Windows voice go on.")]
    public void At_his_spending_limit_the_plan_he_pays_anyway_goes_on(bool hasPlan, string missing, string state)
    {
        using var room = new EngineerRoom();
        if (hasPlan) room.SignIn();
        else room.Secrets.Write("anthropic", Key);
        Directory.CreateDirectory(Path.Combine(room.Folder, "costs"));
        File.WriteAllText(Path.Combine(room.Folder, "costs", $"{DateTime.Now:yyyy-MM}.txt"), $"time;session;service;model;US dollars;exact or about\n{DateTime.Now:yyyy-MM-dd} 00:00:01;0011AABB;openai;gpt-live;6;exact");
        room.Apply(settings => settings.Engineer.MonthlyLimit = 5);
        Assert.Equal((missing, state), (((IRaceQuestions)room.Service).Missing, room.Service.State.Text));
    }

    [Fact]
    public void A_touch_of_the_talk_button_that_means_nothing_else_marks_the_moment()
    {
        using var room = new EngineerRoom();
        room.Apply();
        room.Press(held: 20);
        room.Until(() => room.Sent.Contains(new AppCommand(CommandKind.Mark)), "the mark");
        Assert.Empty(room.Voice.Spoken);
    }
}

/// <summary>The app around the engineer, made of stand-ins that work in real time. The thread of the race is a real one.</summary>
internal sealed class EngineerRoom : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-engineer-").FullName;
    private EngineerService? _service;
    private RaceMemory? _memory;
    private readonly SetupLab _lab = new(NoKnowledge.Instance, NoCars.Instance, RunAtOnce.Instance);

    public EngineerRoom(bool isLive = false, bool inGarage = false)
    {
        Race = new RaceThread(isLive, inGarage ? _lab.Follow : null);
        Screen = new OverlayContext(Race.State);
        Settings.Engineer.WarningAccepted = EngineerPage.WarningVersion;
        Logins = new EngineerLogins(Secrets, new ChatGptSignIn(Web, Secrets, Opened.Enqueue));
    }

    public AppSettings Settings { get; } = new();
    public MemorySecrets Secrets { get; } = new();
    public FakeWeb Web { get; } = new();
    public RaceThread Race { get; }
    public OverlayContext Screen { get; }
    public QuickVoice Voice { get; init; } = new();
    public CountedSound Sound { get; } = new();
    public EngineerLogins Logins { get; private set; }
    /// <summary>The free ones, which are not on this PC unless a test puts them there.</summary>
    public LocalEars? Ears { get; set; }
    public ConcurrentQueue<string> Opened { get; } = new();
    public ConcurrentQueue<AppCommand> Sent { get; } = new();
    /// <summary>What was shown to a driver who sits before no game, and how often his page had something new.</summary>
    public ConcurrentQueue<string> Told { get; } = new();
    public int Shown;
    public bool Drives { get; set; }
    /// <summary>What the switch "Debug" keeps.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;
    public string Folder => _folder;
    public RaceMemory Memory => _memory ??= new RaceMemory(_folder, RunAtOnce.Instance);

    public EngineerService Service => _service ??= new EngineerService(new EngineerSurroundings
    {
        Race = Race, Screen = Screen, Pits = new NoPits(), Worker = RunAtOnce.Instance, Folder = _folder, Change = change => change(Settings), Send = Sent.Enqueue,
        Lab = _lab, Cars = NoCars.Instance, Manual = _ => "", Races = Memory, Drives = () => Drives, Tell = Told.Enqueue, Shown = () => Interlocked.Increment(ref Shown), Book = Book,
    }, Sound, Voice, Ears ?? new LocalEars(new EarsStore(Web, _folder, EarsParts.All, TimeProvider.System), _ => throw new NotSupportedException(), () => "", TimeProvider.System), Web, Logins, _folder);

    public void Apply(Action<AppSettings>? change = null)
    {
        change?.Invoke(Settings);
        Service.Apply(Settings.Copy());
    }

    /// <summary>With his ChatGPT plan, before anybody has asked for the service.</summary>
    public void SignIn()
    {
        Secrets.Write("openai-plan", """{"Client":"app","Plan":true,"Access":"a","Refresh":"r","Identity":"i","Expires":4000000000,"Earliest":0}""");
        Logins = new EngineerLogins(Secrets, new ChatGptSignIn(Web, Secrets, Opened.Enqueue));
    }

    public bool Press(int held = 0)
    {
        var isTaken = Service.Handle(new AppCommand(CommandKind.Talk));
        Thread.Sleep(held);
        Service.Handle(new AppCommand(CommandKind.Talk, Released: true));
        return isTaken;
    }

    public void Until(Func<bool> happened, string what, double most = 8)
    {
        for (var watch = Stopwatch.StartNew(); !happened(); Thread.Sleep(5)) Assert.True(watch.Elapsed.TotalSeconds < most, $"did not happen: {what}. The engineer has said: {string.Join(" / ", Voice.Spoken)}. The buttons mean: {string.Join(", ", Screen.Card.Keys)}");
    }

    public void Dispose()
    {
        _service?.Dispose();
        _memory?.Dispose();
        Race.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The last costs are still being written.
        }
    }

    private sealed class NoPits : IPitCommands
    {
        public bool Supported => false;
        public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop) => Task.FromResult(PitOrderResult.NotSupported);
    }
}

/// <summary>Like the loop of the app: questions and frames one after the other on a thread of its own.</summary>
internal sealed class RaceThread : IRaceAccess, IDisposable
{
    private readonly Stopwatch _since = Stopwatch.StartNew();
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly RaceSimulator? _race;
    private readonly Frame _frame = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile Action<RaceState>? _follower;
    private readonly Action<RaceState>? _garage;
    private RaceInfo? _testing;
    private int _asked, _follows;

    /// <param name="garage">He stands in the garage of a test session after some laps, and this watches too.</param>
    public RaceThread(bool isLive, Action<RaceState>? garage = null)
    {
        _garage = garage;
        if (isLive) _race = new RaceSimulator(DemoScript.Dry);
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
    }

    public RaceState State { get; } = new(NoKnowledge.Instance);
    public int Asked => _asked;
    /// <summary>How often somebody began to follow.</summary>
    public int Follows => _follows;
    public int Frames { get; private set; }
    public Action<RaceState>? Follower => _follower;
    public ConcurrentQueue<Exception> Faults { get; } = new();
    /// <summary>Later than all the laps that were driven before a test begins. The clock of a PC that was switched on a minute ago is not, and then time would run backwards.</summary>
    public double Clock => 1000 + _since.Elapsed.TotalSeconds;

    public void Follow(Action<RaceState>? everyFrame)
    {
        if (everyFrame is not null) _follows++;
        _follower = everyFrame;
    }

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        Interlocked.Increment(ref _asked);
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posts.Enqueue(() => answer.SetResult(question(State)));
        _wake.Set();
        return answer.Task.WaitAsync(stop);
    }

    private void Run()
    {
        const double frame = 1 / 60.0;
        _race?.RunUntil(_garage is null ? 200 : 600, 0.5, _frame, _ =>
        {
            State.Update(_frame, _garage is null ? _race.Info : _testing ??= InGarage(_race.Info));
            _garage?.Invoke(State);
        });
        while (!_stop)
        {
            _wake.WaitOne(_race is null ? 1000 : (int)(frame * 1000));
            try
            {
                while (_posts.TryDequeue(out var post)) post();
                if (_race is null) continue;
                _race.Step(frame, _frame);
                _frame.Clock = Clock;
                if (_garage is not null) (_frame.Player.Driving, _frame.Player.InGarage) = (false, true);
                State.Update(_frame, _garage is null ? _race.Info : _testing ??= InGarage(_race.Info));
                Frames++;
                _garage?.Invoke(State);
                _follower?.Invoke(State);
            }
            catch (Exception error)
            {
                Faults.Enqueue(error);
            }
        }
    }

    private static RaceInfo InGarage(RaceInfo info) => info with
    {
        Sessions = [new SessionItem(0, SessionKind.Testing, "Testing", 7200, -1)], EventKey = "", Setup = new SetupSheet("demogt3", "mine", 1, new Dictionary<string, string> { ["Chassis/FrontBrakes/ArbBlades"] = "4", ["Chassis/Rear/RearWingAngle"] = "7 degrees" }),
        PlayerCar = info.PlayerCar with { Path = "demogt3" },
    };

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join();
        _wake.Dispose();
    }
}

/// <summary>Speaks quickly, and remembers what.</summary>
internal sealed class QuickVoice : ILocalVoice
{
    private int _asked;

    public double SecondsPerWord { get; set; } = 0.03;
    public ConcurrentQueue<string> Spoken { get; } = new();
    /// <summary>Windows has no voice for this language, as <see cref="LocalVoice"/> says it.</summary>
    public string Missing { get; set; } = "";
    /// <summary>How often somebody wanted to know the voices or to hear one.</summary>
    public int Asked => _asked;

    public string Provider => "windows";
    public int SampleRate => Mixer.Rate;
    public bool Exact => true;

    public IReadOnlyList<VoiceInfo> Voices
    {
        get
        {
            Interlocked.Increment(ref _asked);
            return [new("one", "One", ["en-US", "pt-BR"])];
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        Interlocked.Increment(ref _asked);
        await Task.Yield();
        if (Missing.Length > 0) throw new AiException(new AiError(AiErrorKind.BadRequest, "no-voice", Missing, null, Retryable: false));
        Spoken.Enqueue(text);
        var sound = new byte[(int)(text.Split(' ').Length * SecondsPerWord * SampleRate) * 2];
        // A tone that every ear would hear.
        for (var i = 1; i < sound.Length; i += 40) sound[i] = 40;
        yield return sound;
    }
}

/// <summary>Counts what is opened, and listens to what comes out.</summary>
internal sealed class CountedSound : ISoundSystem
{
    private readonly NoSound _nowhere = new();
    private int _opened, _microphones;
    private volatile bool _isLoud;

    public int Opened => _opened;
    public int Microphones => _microphones;
    /// <summary>Something was to be heard since <see cref="Listen"/>.</summary>
    public bool IsLoud => _isLoud;
    public void Listen() => _isLoud = false;

    public IReadOnlyList<AudioDevice> Speakers() => _nowhere.Speakers();
    /// <summary>The microphone of Windows is a headset without a cable.</summary>
    public bool IsBluetooth { get; set; }
    IReadOnlyList<AudioDevice> ISoundSystem.Microphones() => [.. _nowhere.Microphones().Select(device => device with { Bluetooth = IsBluetooth })];
    public string DefaultSpeaker() => _nowhere.DefaultSpeaker();

    public IOpenSpeaker OpenSpeaker(string deviceId)
    {
        Interlocked.Increment(ref _opened);
        return new Ear(this, _nowhere.OpenSpeaker(deviceId));
    }

    public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate)
    {
        Interlocked.Increment(ref _opened);
        Interlocked.Increment(ref _microphones);
        return _nowhere.OpenMicrophone(deviceId, sampleRate);
    }

    private sealed class Ear(CountedSound owner, IOpenSpeaker speaker) : IOpenSpeaker
    {
        public string Id => speaker.Id;
        public bool Bluetooth => speaker.Bluetooth;
        public bool Muted => speaker.Muted;
        public int Waiting => speaker.Waiting;
        public (long Samples, double Time) Heard => speaker.Heard;

        public void Write(ReadOnlySpan<short> sound)
        {
            if (sound.ContainsAnyExceptInRange((short)-50, (short)50)) owner._isLoud = true;
            speaker.Write(sound);
        }

        public void Dispose() => speaker.Dispose();
    }
}
