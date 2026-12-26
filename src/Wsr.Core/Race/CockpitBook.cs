using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the driver had set on his last clean laps, oldest first: by the name of the control, on dry and on wet tyres.</summary>
internal sealed record CockpitDocument(Dictionary<string, List<float>> Dry, Dictionary<string, List<float>> Wet) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(CockpitDocument))]
internal sealed partial class CockpitJson : JsonSerializerContext;

/// <summary>Which values the driver himself normally uses in this car on this track, dry and wet apart. Never a recommendation, only his own habit.</summary>
public sealed class CockpitBook : RaceModule
{
    private const int Enough = 8, Kept = 40;
    /// <summary>What costs time for a whole stint when it is forgotten, the dearest first. In iRacing hardly any car lets the driver choose the hybrid mode; in all others it never changes.</summary>
    private static readonly InCarControl[] Watched = [InCarControl.HybridMode, InCarControl.TractionControl, InCarControl.Abs, InCarControl.FuelMixture, InCarControl.EngineMap, InCarControl.BrakeBias];
    private readonly List<float>[] _dry = [.. Watched.Select(_ => new List<float>(Kept))], _wet = [.. Watched.Select(_ => new List<float>(Kept))];
    /// <summary>For each of them: the lap and the session time in which the driver last turned it, and the value he was already asked about.</summary>
    private readonly int[] _turnedIn = new int[Watched.Length];
    private readonly double[] _turnedAt = new double[Watched.Length];
    private readonly float[] _asked = new float[Watched.Length];
    private long _seen;
    /// <summary>
    /// Since the last stop began (new tyres, a full tank) or the last yellow ended he may have to change something, and it is easy to
    /// forget. NaN = he was asked about it, or there was nothing.
    /// </summary>
    private double _since;
    private bool _news;
    /// <summary>Where his habits in this car on this track are kept, null until both are known.</summary>
    private KnowledgeKey? _key;

    public CockpitBook(RaceState race) : base(race) => Clear();

    /// <summary>The middle value of at least eight clean laps, unknown before.</summary>
    public Reading Usual(InCarControl control, TyreKind tyre) =>
        LapsOf(Array.IndexOf(Watched, control), tyre) is { Count: >= Enough } laps ? Reading.Measured(At(CollectionsMarshal.AsSpan(laps), 0.5f)) : Reading.Unknown;

    /// <summary>
    /// A control that has stood at another value than usual for a full lap after a stop or a yellow, and that he has not touched
    /// since. It stays for a lap or until he turns it; each value is asked about only once. Count = nothing forgotten.
    /// </summary>
    public InCarControl Forgotten { get; private set; } = InCarControl.Count;

    public override void Reset()
    {
        Clear();
        _seen = Race.Events.LastNumber;
    }

    private void Clear()
    {
        foreach (var laps in (ReadOnlySpan<List<float>>)[.. _dry, .. _wet]) laps.Clear();
        Array.Fill(_turnedIn, -1);
        Array.Fill(_turnedAt, double.NegativeInfinity);
        Array.Fill(_asked, float.NaN);
        (_since, _news, _key, Forgotten) = (double.NaN, false, null, InCarControl.Count);
    }

    /// <summary>LMU knows the car only when the driver sits in it, perhaps after some laps of a teammate. What was kept is older than what has been seen by then.</summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        var key = new KnowledgeKey("cockpit", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _key = key;
        // A big update may have given the steps of a switch another meaning.
        if (Race.Knowledge.Load(key, CockpitJson.Default.CockpitDocument) is not { } document || GameUpdate.Between(Info.Sim, document.GameBuild, Info.GameBuild)) return;
        for (var i = 0; i < Watched.Length; i++)
        {
            var name = Watched[i].ToString();
            _dry[i].InsertRange(0, (document.Dry.GetValueOrDefault(name) ?? []).TakeLast(Kept - _dry[i].Count));
            _wet[i].InsertRange(0, (document.Wet.GetValueOrDefault(name) ?? []).TakeLast(Kept - _wet[i].Count));
        }
    }

    public override void Store()
    {
        if (!_news || _key is not { } key) return;
        Race.Knowledge.Save(key, new CockpitDocument(ByName(_dry), ByName(_wet)) { GameBuild = Info.GameBuild }, CockpitJson.Default.CockpitDocument);

        static Dictionary<string, List<float>> ByName(List<float>[] all) =>
            Watched.Zip(all).Where(pair => pair.Second.Count > 0).ToDictionary(pair => pair.First.ToString(), pair => new List<float>(pair.Second));
    }

    public override void Update()
    {
        if (_key is null) Recall();
        while (Race.Events.TryNext(ref _seen, out var news))
        {
            var mine = news.Car >= 0 && news.Car == Race.Me;
            switch (news.Kind)
            {
                // In practice he tries things out, and in the garage nobody sees what he turns.
                case RaceEventKind.CautionEnded when Race.Session.IsRace: _since = news.SessionTime; break;
                // That he has come in is only sure some seconds after the line, and he may have turned something meanwhile.
                case RaceEventKind.PitEntered when mine && Race.Session.IsRace: _since = Race.Pits[news.Car].EnteredAt is > 0 and var line ? line : news.SessionTime; break;
                case RaceEventKind.ControlChanged when mine && Array.IndexOf(Watched, (InCarControl)news.Other) is >= 0 and var i:
                    (_turnedAt[i], _turnedIn[i]) = (news.SessionTime, news.Lap);
                    if (Forgotten == Watched[i]) Forgotten = InCarControl.Count;
                    break;
                case RaceEventKind.LapCompleted when mine && Race.Laps[news.Car].All is [.., var lap]: TakeLap(lap); break;
            }
        }
    }

    private void TakeLap(in LapRecord lap)
    {
        Forgotten = InCarControl.Count;
        var tyre = Race.Tyres.Kind(Race.Me) is not TyreKind.Unknown and var kind ? kind : TyreMark.KindOf(lap.Tyre);
        if (tyre == TyreKind.Unknown || !lap.IsClean) return;
        if (!double.IsNaN(_since)) Forgotten = LookFor(tyre);
        _since = double.NaN;
        for (var i = 0; i < Watched.Length; i++)
        {
            var value = Frame.Player.Control(Watched[i]);
            // Turned on this lap or since the line: nobody knows how he drove it.
            if (float.IsNaN(value) || _turnedIn[i] >= lap.Number) continue;
            var laps = LapsOf(i, tyre)!;
            if (laps.Count == Kept) laps.RemoveAt(0);
            laps.Add(value);
            _news = true;
        }
    }

    private InCarControl LookFor(TyreKind tyre)
    {
        for (var i = 0; i < Watched.Length; i++)
        {
            var value = Frame.Player.Control(Watched[i]);
            if (_turnedAt[i] >= _since || value.Equals(_asked[i]) || !IsUnusual(value, CollectionsMarshal.AsSpan(LapsOf(i, tyre)))) continue;
            _asked[i] = value;
            return Watched[i];
        }
        return InCarControl.Count;
    }

    /// <summary>
    /// Beyond everything he used on nine of ten laps: some drivers move the brake balance all race long. The laps since he has
    /// had this value do not count, they are what the question is about.
    /// </summary>
    private static bool IsUnusual(float value, ReadOnlySpan<float> laps)
    {
        while (laps is [.., var last] && last.Equals(value)) laps = laps[..^1];
        return laps.Length >= Enough && (value < At(laps, 0.05f) - 0.4f || value > At(laps, 0.95f) + 0.4f);
    }

    private List<float>? LapsOf(int watched, TyreKind tyre) => watched < 0 ? null : tyre switch { TyreKind.Dry => _dry[watched], TyreKind.Wet => _wet[watched], _ => null };

    /// <summary>The value below which this share of the laps lies.</summary>
    private static float At(ReadOnlySpan<float> laps, float share)
    {
        Span<float> sorted = stackalloc float[Kept];
        laps.CopyTo(sorted);
        sorted = sorted[..laps.Length];
        sorted.Sort();
        return sorted[(int)MathF.Round((sorted.Length - 1) * share)];
    }
}
