namespace Wsr.Core.Settings;

public enum TalkLevel : byte
{
    /// <summary>Only what cannot wait.</summary>
    Quiet,
    /// <summary>Important changes, at most about once per lap.</summary>
    Normal,
    Talkative,
}

public enum Character : byte { CalmPro, Motivator, ToughCoach }

/// <summary>Who changes the program when the driver wants it: the AI with his key, or his own Claude Code on this PC.</summary>
public enum WorkshopWorker : byte { Key, ClaudeCode }

public enum SpeakPlace : byte
{
    /// <summary>Right after a corner plus the chosen delay.</summary>
    AfterCorner,
    /// <summary>Only on straights that are long enough for the whole sentence.</summary>
    Straights,
    Anywhere,
}

/// <summary>How hard an AI thinks before it answers. More takes longer and costs more.</summary>
public enum Effort : byte { Low, Medium, High, ExtraHigh, Max }

/// <summary>One AI service in one role.</summary>
public class ProviderChoice
{
    /// <summary>
    /// "openai", "openai-plan", "anthropic", "google", "xai", "windows" (voice only), "none", or empty = automatic: the best
    /// service for this job that the driver has a key for.
    /// </summary>
    public string Provider = "";
    /// <summary>Empty = the recommended model of that provider.</summary>
    public string Model = "";
}

/// <summary>An AI that thinks, and how it does. What a model does not know is left out when it is asked.</summary>
public sealed class BrainChoice : ProviderChoice
{
    public Effort Effort = Effort.Medium;
    /// <summary>It answers without thinking first.</summary>
    public bool Still;
    /// <summary>The same model on faster machines, for more money.</summary>
    public bool Fast;
}

public sealed class EngineerSettings
{
    public bool On = true;
    /// <summary>Which text of the one-time warning about game rules was accepted, 0 = none.</summary>
    public int WarningAccepted;

    /// <summary>Who talks. Windows is free and works at once; live voices cost money, so the driver chooses them himself.</summary>
    public ProviderChoice Voice = new() { Provider = "windows" };
    /// <summary>Who listens: "openai", "google", "xai", or "pc" for the free ears. Empty = the voice itself, or the free ears, or the best service with a key. When nobody can, the talk button says so.</summary>
    public ProviderChoice Ears = new();
    /// <summary>Name of the voice, empty = the recommended one for language and character.</summary>
    public string VoiceName = "";
    /// <summary>Another AI that answers while he drives. Empty or "none" = nobody, then his brain does. See <see cref="HasAnother"/>.</summary>
    public BrainChoice QuickBrain = new();
    /// <summary>His brain, for everything he is asked. The name is as old as the file.</summary>
    public BrainChoice DeepBrain = new();
    /// <summary>The AI of the workshop. Empty = the same as his brain.</summary>
    public BrainChoice WorkshopBrain = new();

    /// <summary>"en", "pt-BR", "pt-PT", "es-ES" or "es-419". Never without the country: voices, recognisers and number words differ.</summary>
    public string Language = "en";
    /// <summary>Whoever speaks Portuguese to him gets his answer in Portuguese, and it goes on in that language.</summary>
    public bool FollowsLanguage = true;
    public Character Character = Character.CalmPro;
    public TalkLevel TalkLevel = TalkLevel.Normal;
    /// <summary>Kinds of calls the driver has switched off, by their name.</summary>
    public List<string> SilentKinds = [];
    public SpeakPlace SpeakPlace = SpeakPlace.AfterCorner;
    /// <summary>Seconds after the corner before speech starts.</summary>
    public float SpeakDelay = 1;
    /// <summary>Keep the voice connected all the time instead of only when somebody talks. Faster and much more expensive.</summary>
    public bool StayConnected;
    /// <summary>Send driver names to the AI service. Off = car numbers only.</summary>
    public bool SendNames = true;
    /// <summary>US dollars per month, 0 = no limit.</summary>
    public float MonthlyLimit;
    /// <summary>US dollars per session, 0 = no limit.</summary>
    public float SessionLimit;
    /// <summary>US dollars for one order to the workshop, after which it asks whether to go on. 0 = it never asks.</summary>
    public float WorkshopLimit = 5;
    public WorkshopWorker WorkshopWorker = WorkshopWorker.Key;
    public bool RadioSound = true;
    /// <summary>0..1.</summary>
    public float Volume = 0.9f;
    /// <summary>Empty = the Windows default.</summary>
    public string Speaker = "";
    /// <summary>Milliseconds from Windows to the ear, by the id of a speaker, where the driver has set them: wireless headphones are late, and what belongs to a moment is sent so much earlier. Not here = as usual for its kind.</summary>
    public Dictionary<string, int> SpeakerDelays = [];
    public string Microphone = "";
    /// <summary>LMU's own race director already reads out flags and penalties: leave those to it.</summary>
    public bool LeaveFlagsToGame = true;

    /// <summary>
    /// Another AI answers while he drives. Before there was one AI for everything, he could name a company for each of two jobs: the same one twice, and no model, was
    /// never the wish for a weaker one in the car.
    /// </summary>
    /// <param name="brain">The service that thinks for him otherwise.</param>
    public bool HasAnother(string brain) => QuickBrain.Provider is not ("" or "none") && (QuickBrain.Model.Length > 0 || QuickBrain.Provider != brain);

    /// <summary>The same in another language. Only to read from: the lists in it are those of this one.</summary>
    public EngineerSettings In(string language)
    {
        var other = (EngineerSettings)MemberwiseClone();
        other.Language = language;
        return other;
    }
}

public enum RecordWhen : byte { Never, Ask, TestingAndPractice, Always }

public sealed class SetupLabSettings
{
    /// <summary>
    /// Bought setups. False = fully restricted: nothing from such a setup, not even a difference, ever leaves this PC.
    /// True = fully allowed. There is no middle.
    /// </summary>
    public bool BoughtSetupsAllowed;
    /// <summary>When to switch on iRacing's own telemetry file.</summary>
    public RecordWhen Telemetry = RecordWhen.TestingAndPractice;
    /// <summary>Days after which telemetry files the app started itself are deleted, 0 = never.</summary>
    public int KeepTelemetryDays = 7;
    /// <summary>Write a short summary after every session of more than ten laps.</summary>
    public bool Summaries = true;
    /// <summary>Look for new versions of car manuals once a week, only for cars that are driven.</summary>
    public bool CheckManuals = true;
}
