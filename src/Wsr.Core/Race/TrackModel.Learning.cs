using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Race;

/// <summary>How the track is learned from the player's own laps, and what is kept for next time.</summary>
public sealed partial class TrackModel
{
    /// <summary>Clean laps after which the corners are fixed, and after which they are not looked for again, in later sessions either.</summary>
    internal const int FirstLaps = 2;
    private const int EnoughLaps = 5;
    /// <summary>Samples before a lap that may still be needed: its first corner begins on the straight before the line.</summary>
    internal const int BeforeTheLap = 1500;
    /// <summary>A lap the game calls invalid still shows how the driver gets round.</summary>
    internal const LapMarks NotNormal = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incident | LapMarks.OffTrack | LapMarks.First | LapMarks.Incomplete | LapMarks.Slow
        | LapMarks.TrackChanged;
    /// <summary>m/s2. A lap that never pushes the car harder to the side says nothing about what is hard. Road cars in the rain still reach 6.</summary>
    private const float LeastForce = 5;

    private readonly Road _dryRoad = new("lap-dry"), _wetRoad = new("lap-wet");
    /// <summary>The first clean laps of this session in any weather: the road is always the same.</summary>
    private readonly List<TrackLap> _laps = [];
    /// <summary>The last times the player crossed the line: the first sample behind it.</summary>
    private readonly (long Sample, double At)[] _lines = new (long, double)[4];
    /// <summary>The corners in use, and what all laps of this session together say.</summary>
    private IReadOnlyList<RoadBend> _bends = [], _found = [];
    private IReadOnlyList<Corner> _fromLastTime = [];
    private KnownTurn[] _turns = [];
    private IReadOnlyList<CornerName> _names = [];
    /// <summary>The names are in the store. When it has none any more, the driver has erased them.</summary>
    private bool _areNamesKept;
    private int _restsOn, _lineCount;
    /// <summary>The unbroken stretch on the track that the car is on, and the part of it driven at racing speed: in laps, and the first sample.</summary>
    private (float Laps, long From) _stretch, _raced;
    private long _seen;
    private bool _drafting, _recalled;
    /// <summary>The shape in which corners were looked for. / The corners in use come from it: nobody has driven them for us yet.</summary>
    private IReadOnlyList<TrackPoint> _read = [];
    private bool _isRead;
    /// <summary>The kinks of <see cref="Turns"/>, all of these, and the shape and the bends for which they were looked for.</summary>
    private Corner[] _kinks = [], _withKinks = [];
    private (IReadOnlyList<TrackPoint> Shape, IReadOnlyList<RoadBend> Bends) _kinksOf;
    /// <summary>The numbers that were given by counting, and to which stretch of road.</summary>
    private readonly List<(float Place, float From, float Long, bool Left, int Number)> _counted = [];

    private Road RoadNow => _wet ? _wetRoad : _dryRoad;

    /// <summary>What one more lap has taught.</summary>
    /// <param name="Normal">The middle one of the newest laps in this weather.</param>
    /// <param name="Whole">The middle one of all laps of this session.</param>
    private sealed record Lesson(TrackLap Lap, TrackLap Normal, TrackLap Whole, IReadOnlyList<RoadBend> Bends, float HardestForce);

    /// <summary>The driver's laps in one kind of weather.</summary>
    private sealed class Road(string topic)
    {
        private const int Newest = 5;

        public string Topic => topic;
        public List<TrackLap> Laps { get; } = [];
        public TrackLap? Normal { get; private set; }
        public TrackPace? Pace { get; set; }
        public IReadOnlyList<Corner> Corners { get; set; } = [];

        public void Add(TrackLap lap, TrackLap normal)
        {
            if (Laps.Count == Newest) Laps.RemoveAt(0);
            Laps.Add(lap);
            Normal = normal;
        }

        public void Clear()
        {
            Laps.Clear();
            (Normal, Pace, Corners) = (null, null, []);
        }
    }

    // ---- driving ----

    private void Record(PlayerSample player, in CarSample me, bool rolls)
    {
        var before = Trace.Count > 0 ? Trace.Last.Place : 0;
        var driving = Race.Driving;
        var marks = (me.OnPitRoad ? TraceMarks.Pits : 0) | (me.Spot == TrackSpot.OffTrack ? TraceMarks.OffTrack : 0) | (driving.OnKerb ? TraceMarks.Kerb : 0)
            | (driving.InTraffic ? TraceMarks.Traffic : 0) | (driving.InTow ? TraceMarks.Tow : 0) | (driving.IsHeldUp ? TraceMarks.HeldUp : 0);
        var isNew = Trace.Add(new TraceSample
        {
            Time = Frame.SessionTime, Place = Here, Speed = player.Speed, Forward = player.ForwardSpeed, Side = player.SideSpeed, Yaw = player.YawRate, Heading = player.Heading,
            Pitch = player.Pitch, Steering = player.Steering, Throttle = _effort.ThrottleOf(player), Brake = player.Brake, Gear = player.Gear, Load = Load, Marks = marks,
        }, Length);
        if (!isNew) return;
        var (place, now) = (Trace.Last.Place, Trace.Count - 1);
        var way = LapPlace.Way(before, place);
        _stretch = Trace.Last.Is(TraceMarks.Gap | TraceMarks.Pits) ? (0, now) : (_stretch.Laps + way, _stretch.From);
        _raced = _stretch.From == now || rolls ? (0, now) : (_raced.Laps + way, _raced.From);
        if (!Trace.Last.Is(TraceMarks.Gap) && before > 0.9f && place < 0.1f) _lines[_lineCount++ % _lines.Length] = (now, Frame.SessionTime);
        Trace.Keep = _lineCount > 1 ? _lines[(_lineCount - 2) % _lines.Length].Sample - BeforeTheLap : _stretch.From;
        if ((_bends.Count > 0 && !_isRead) || _drafting) return;
        Trace.Keep = Math.Min(Trace.Keep, Math.Min(_stretch.From, _raced.From));
        const float whole = 1.002f;
        // Behind the safety car and before the start drivers weave: that shows the way, but no corners and no braking.
        if (_raced.Laps > whole) Draft(_raced.From, corners: true);
        else if (_stretch.Laps > whole && Outline.Count == 0) Draft(_stretch.From, corners: false);
    }

    /// <summary>The samples of a finished lap from line to line, with one more at both ends. False when it was not seen as a whole.</summary>
    internal bool TryLap(in LapRecord lap, out long from, out long until)
    {
        for (var i = _lineCount - 1; i > Math.Max(0, _lineCount - _lines.Length); i--)
        {
            var (start, end) = (_lines[(i - 1) % _lines.Length], _lines[i % _lines.Length]);
            if (!(Math.Abs(end.At - lap.EndedAt) < 1 && Math.Abs(end.At - start.At - lap.Time) < 1)) continue;
            (from, until) = (start.Sample - 1, end.Sample + 1);
            return from >= 0;
        }
        (from, until) = (0, 0);
        return false;
    }

    // ---- learning ----

    private void TakeLaps()
    {
        while (Race.Events.TryNext(ref _seen, out var happened))
            if (happened.Kind == RaceEventKind.LapCompleted && happened.Car == Race.Me && Race.Laps[Race.Me].All is [.., var lap]) Learn(lap);
    }

    private void Learn(in LapRecord lap)
    {
        if ((lap.Marks & NotNormal) != 0 || !TryLap(lap, out var from, out var until)) return;
        var road = Wet(lap.Wetness, lap.Tyre) ? _wetRoad : _dryRoad;
        var (samples, length, turns, count) = (Trace.Borrow(from, until), Length, _turns, Info.Track.TurnCount);
        TrackLap[] recent = [.. road.Laps], before = [.. _laps];
        Race.InBackground(() => Study(samples, length, recent, before, turns, count), lesson => Take(lesson, road));
    }

    /// <summary>A new track, and the car has been everywhere once: enough for a first idea, whatever kind of lap it was.</summary>
    private void Draft(long from, bool corners)
    {
        var (samples, length, turns, count) = (Trace.Borrow(from, Trace.Count), Length, _turns, Info.Track.TurnCount);
        _drafting = true;
        _stretch = (0, Trace.Count - 1);
        if (corners) _raced = _stretch;
        Race.InBackground(() => Study(samples, length, [], [], turns, count), lesson =>
        {
            _drafting = false;
            if (lesson is null || (_bends.Count > 0 && !_isRead)) return;
            _outline.Take(lesson.Lap);
            if (!corners || lesson.Bends.Count == 0) return;
            RoadNow.Add(lesson.Lap, lesson.Normal);
            Use(Better(lesson.Bends));
            RoadNow.Laps.Clear();
        }, () => _drafting = false);
    }

    /// <summary>Until the driver has been round himself the shape of the road shows where its corners are: others may have drawn it, or an earlier evening.</summary>
    private void ReadShape()
    {
        _read = Outline;
        var (shape, length, turns, count) = (Outline, Length, _turns, Info.Track.TurnCount);
        Race.InBackground(() => TrackCorners.Corners(TrackCorners.CurveOf(shape, length), length / TrackLap.StepsFor(length), turns, count, normal: null), bends =>
        {
            if (bends.Count == 0 || (_bends.Count > 0 && !_isRead)) return;
            _fromLastTime = TrackCorners.Shown(bends, TrackLap.StepsFor(length));
            Use(bends);
            _isRead = true;
        });
    }

    private static Lesson? Study(ArraySegment<TraceSample> samples, float length, TrackLap[] recent, TrackLap[] before, KnownTurn[] turns, int count)
    {
        // In a spin the car turns where the road does not.
        const float spin = 0.5f;
        var spins = samples.Any(sample => sample.Speed > Walking && MathF.Abs(sample.Side) > spin * sample.Speed);
        var lap = spins ? null : TrackLap.From(samples, length);
        var forces = samples.Select(sample => MathF.Abs(sample.Yaw * sample.Speed)).Where(float.IsFinite).Order().ToArray();
        TrackTrace.GiveBack(samples);
        if (lap is null) return null;
        var whole = before.Length < EnoughLaps ? TrackLap.Middle([.. before, lap]) : lap;
        var bends = TrackCorners.Corners(whole.Curve, whole.Metres, turns, count, whole);
        return new Lesson(lap, TrackLap.Middle([.. recent, lap]), whole, bends, forces.Length == 0 ? 0 : forces[(int)(forces.Length * 0.98f)]);
    }

    private void Take(Lesson? lesson, Road road)
    {
        // No track is without corners: on such a lap nobody could see them.
        if (lesson is null || lesson.Bends.Count == 0) return;
        road.Add(lesson.Lap, lesson.Normal);
        if (lesson.HardestForce > LeastForce) _effort.HardestForce = lesson.HardestForce;
        if (_laps.Count < EnoughLaps)
        {
            _laps.Add(lesson.Lap);
            _found = Better(lesson.Bends);
            if (_laps.Count > _restsOn) _outline.Take(lesson.Whole);
        }
        var known = _laps.Count >= FirstLaps;
        // The track may have been rebuilt since last time.
        if (!Ready || (_recalled && known && AreOthers(_found, _bends)))
        {
            (Ready, _restsOn) = (known, known ? _laps.Count : 0);
            Use(_found);
        }
        else NameAndTime();
        if (known) _recalled = false;
    }

    /// <summary>
    /// These, or those in use when the list of the circuit fits only to them. On a single lap of his that can be so, and then all numbers would change, and change back with the next lap.
    /// </summary>
    private IReadOnlyList<RoadBend> Better(IReadOnlyList<RoadBend> bends)
    {
        return IsListed(bends) || !IsListed(_bends) ? bends : _bends;

        bool IsListed(IReadOnlyList<RoadBend> some) => TrackTurns.Fit(_turns, some, Length / TrackLap.StepsFor(Length)).Length > 0;
    }

    /// <summary>From now on these are the corners.</summary>
    private void Use(IReadOnlyList<RoadBend> bends)
    {
        (_bends, _isRead) = (bends, false);
        Version++;
        NameAndTime();
    }

    /// <summary>More than a quarter of the real corners has no counterpart in the other list.</summary>
    private static bool AreOthers(IReadOnlyList<RoadBend> now, IReadOnlyList<RoadBend> before)
    {
        const float real = 30;
        var (all, alone) = (0, 0);
        Count(now, before);
        Count(before, now);
        return alone * 4 > all;

        void Count(IReadOnlyList<RoadBend> these, IReadOnlyList<RoadBend> those)
        {
            foreach (var bend in these)
            {
                if (MathF.Abs(bend.Degrees) < real) continue;
                all++;
                if (!those.Any(other => other.Left == bend.Left && other.Start < bend.End && other.End > bend.Start)) alone++;
            }
        }
    }

    /// <summary>Goes through the corners as the driver takes them now, and gives them their numbers and names.</summary>
    private void NameAndTime()
    {
        foreach (var road in (ReadOnlySpan<Road>)[_dryRoad, _wetRoad])
        {
            if (road.Normal is not { } normal || _bends.Count == 0) continue;
            road.Corners = Named(TrackCorners.Drive(_bends, normal));
            road.Pace = new TrackPace(normal, road.Corners);
        }
        _fromLastTime = Named([.. _fromLastTime]);
        Corners = RoadNow.Corners is { Count: > 0 } now ? now : _dryRoad.Corners is { Count: > 0 } dry ? dry : _wetRoad.Corners is { Count: > 0 } wet ? wet : _fromLastTime;
        FindKinks();
        _withKinks = [.. Corners.Concat(_kinks).OrderBy(corner => corner.Apex)];
    }

    private void FindKinks()
    {
        if (_turns.Length == 0 || Outline.Count == 0 || Corners.Count == 0 || Corners.Count != _bends.Count) (_kinks, _kinksOf) = ([], default);
        else if (!ReferenceEquals(_kinksOf.Shape, Outline) || !ReferenceEquals(_kinksOf.Bends, _bends))
        {
            var steps = TrackLap.StepsFor(Length);
            var found = TrackCorners.Kinks(TrackCorners.CurveOf(Outline, Length), Length / steps, _bends, _turns);
            (_kinksOf, _kinks) = ((Outline, _bends), [.. TrackCorners.Shown([.. found.Select(kink => kink.Bend)], steps).Zip(found, (corner, kink) => corner with { Number = 0, Official = kink.Turn.Number, Name = kink.Turn.Name })]);
        }
    }

    private Corner[] Named(Corner[] corners)
    {
        if (corners.Length != _bends.Count) return corners;
        var count = Info.Track.TurnCount;
        var known = TrackTurns.Fit(_turns, _bends, Length / TrackLap.StepsFor(Length));
        // Where the game counts otherwise than the circuit, its drivers may see other numbers. Then what he says himself counts more.
        var agreed = known.Length > 0 && (count <= 0 || _turns.Max(turn => turn.Number) == count);
        var counted = known.Length > 0 ? [] : Count();
        for (var i = 0; i < corners.Length; i++) corners[i] = corners[i] with { Official = known.Length > 0 ? known[i]?.Number ?? 0 : counted[i], Name = (known.Length > 0 ? known[i]?.Name : null) ?? "", Own = "" };
        foreach (var name in _names)
        {
            var here = Enumerable.Range(0, corners.Length).Where(i => name.Holds(corners[i].Apex)).OrderBy(i => LapPlace.Apart(corners[i].Apex, name.At)).FirstOrDefault(-1);
            if (here < 0) continue;
            var turn = OwnText.TurnIn(name.Name);
            if (turn > 0 && agreed) continue;
            // No number stands twice. Where they are counted the others follow him, see below.
            for (var i = 0; i < corners.Length && turn > 0 && known.Length > 0 && corners[here].Official != turn; i++)
                if (corners[i].Official == turn) corners[i] = corners[i] with { Official = 0 };
            corners[here] = corners[here] with { Own = name.Name, Official = turn > 0 ? turn : corners[here].Official };
        }
        if (known.Length == 0) CountOn(corners);
        return corners;
    }

    /// <summary>
    /// On a track that is on no list the driver has said which number a corner has, and the counted ones follow him: no number stands twice, and none out of its order. Where there are more
    /// bends than numbers the mildest ones get none.
    /// </summary>
    private static void CountOn(Corner[] corners)
    {
        if (!corners.Any(corner => OwnText.TurnIn(corner.Own) > 0)) return;
        for (int from = 0, last = 0, to = 0; to <= corners.Length; to++)
        {
            var his = to < corners.Length ? OwnText.TurnIn(corners[to].Own) : int.MaxValue;
            if (his == 0) continue;
            var counted = Enumerable.Range(from, to - from).Where(i => corners[i].Official > 0).OrderByDescending(i => corners[i].Turn).Take(his - last - 1).Order().ToList();
            for (var i = from; i < to; i++) corners[i] = corners[i] with { Official = counted.IndexOf(i) is >= 0 and var place ? last + 1 + place : 0 };
            (from, last) = (to + 1, his);
        }
    }

    /// <summary>
    /// The numbers of the bends of a track that is on no list, in driving order. Where the game says how many turns there are and we have found more, the largest ones are meant.
    /// Every lap shows the road a little differently: as long as all numbers find their corner again and no real corner is without one, they stay as they are.
    /// </summary>
    private int[] Count()
    {
        const float near = 0.01f;
        // Of an oval the game sometimes says two where everybody counts four.
        var (numbers, steps, most) = (new int[_bends.Count], (float)TrackLap.StepsFor(Length), _bends.All(bend => bend.Left == _bends[0].Left) ? 0 : Info.Track.TurnCount);
        foreach (var (place, _, _, left, number) in _counted)
        {
            var here = Enumerable.Range(0, numbers.Length).Where(i => numbers[i] == 0 && _bends[i].Left == left && LapPlace.Ahead((_bends[i].Start / steps) - near, place) < ((_bends[i].End - _bends[i].Start) / steps) + (2 * near))
                .OrderBy(i => LapPlace.Apart(_bends[i].Tightest / steps, place)).FirstOrDefault(-1);
            if (here >= 0) numbers[here] = number;
        }
        // One bend has become two: both are the turn that it was.
        foreach (var (_, from, length, left, number) in _counted)
            for (var i = 0; i < numbers.Length; i++)
                if (numbers[i] == 0 && _bends[i].Left == left && LapPlace.Ahead(from, _bends[i].Tightest / steps) < length) numbers[i] = number;
        if (_counted.Count > 0 && numbers.Where(number => number > 0).Distinct().Count() == _counted.Count && !_bends.Where((bend, i) => numbers[i] == 0 && MathF.Abs(bend.Degrees) >= TrackCorners.RealCorner).Any()) return numbers;
        _counted.Clear();
        var meant = Enumerable.Range(0, numbers.Length).OrderByDescending(i => MathF.Abs(_bends[i].Degrees)).Take(most > 0 ? most : numbers.Length).ToHashSet();
        for (var i = 0; i < numbers.Length; i++)
        {
            numbers[i] = meant.Contains(i) ? _counted.Count + 1 : 0;
            if (numbers[i] > 0) _counted.Add((_bends[i].Tightest / steps, _bends[i].Start / steps, (_bends[i].End - _bends[i].Start) / steps, _bends[i].Left, numbers[i]));
        }
        return numbers;
    }

    // ---- what the driver calls them ----

    /// <summary>The driver gives the corner at this place, or the one before it, a name of his own; empty = it is called as before. It is kept at once.</summary>
    /// <param name="moves">No other corner is called so any more: "turn five is Karussell, no, turn six". On the page he sees them all, and both halves of a turn may have one name.</param>
    /// <returns>The place as it is called now. Unknown as long as no corners are.</returns>
    public Place Call(float place, string name, bool moves = false)
    {
        if (CornerBefore(place) is not { } corner) return new Place(PlaceKind.Unknown, 0, "", place);
        LoadNames();
        name = OwnText.Clean(name);
        var (next, turn) = (Corners.MinBy(other => ReferenceEquals(other, corner) ? 1 : LapPlace.Ahead(corner.Apex, other.Apex))!, OwnText.TurnIn(name));
        List<CornerName> names = [.. _names.Where(other => !other.Holds(corner.Apex) && !(moves && (string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase) || (turn > 0 && OwnText.TurnIn(other.Name) == turn))))];
        if (name.Length > 0) names.Add(new CornerName(name, corner.Apex, corner.BrakingStart, corner.Exit, next.BrakingStart));
        _names = names;
        CornerNames.Save(Race.Knowledge, Info.Sim, Info.Track.Key, Length, names);
        Rename();
        return PlaceAt(corner.Apex);
    }

    /// <summary>The corners are called as he calls them now. After a restart in the middle of a session the race state only knows the names from before it.</summary>
    internal void Rename()
    {
        LoadNames();
        NameAndTime();
    }

    /// <summary>As the store has them now. Whoever keeps nothing has them until the session ends.</summary>
    private void LoadNames()
    {
        var kept = CornerNames.Load(Race.Knowledge, Info.Sim, Info.Track.Key, Length);
        (_names, _areNamesKept) = (kept ?? (_areNamesKept ? [] : _names), kept is not null);
    }

    /// <summary>Where the section of every corner begins.</summary>
    internal float[] Cuts() => TrackCorners.Cut(_bends, [.. Corners], TrackLap.StepsFor(Length));

    // ---- from session to session ----

    public override void Reset()
    {
        _outline.Reset();
        _lane.Reset();
        _effort.Reset();
        _dryRoad.Clear();
        _wetRoad.Clear();
        _laps.Clear();
        Trace.Reset();
        ForgetWay();
        (_bends, _found, _turns, _names, _fromLastTime, Corners, _kinks, _withKinks, _kinksOf) = ([], [], [], [], [], [], [], [], default);
        (_restsOn, _lineCount, _stretch, _raced, _read) = (0, 0, default, default, []);
        _counted.Clear();
        Ready = _wet = _drafting = _recalled = _areNamesKept = _isRead = false;
        (Here, SecondsToBraking) = (float.NaN, float.NaN);
        _seen = Race.Events.LastNumber;
        Version++;
    }

    private KnowledgeKey KeyOf(string topic, string car = "") => new(topic, Info.Sim, Info.Track.Key, car);

    public override void Begin()
    {
        if (Info.Track.Key.Length == 0 || !(Length > 0)) return;
        _turns = TrackTurns.Of(Info.Sim, Info.Track);
        LoadNames();
        // if (Race.Knowledge.Load(KeyOf("track"), TrackJson.Default.TrackDocument) is { Corners: not null, Shape: not null, PitLines: not null } known  // 261229-190633 CLA
        // removed  261229-190633 CLA
            // && MathF.Abs(known.Length - Length) < 2) Recall(known);  // 261229-190633 CLA
            // removed  261229-190633 CLA
        ForgetWay();
        if (Layouts().Find(known => Fits(known.Length)) is { } last) Recall(last);
        var steps = TrackLap.StepsFor(Length);
        foreach (var road in (ReadOnlySpan<Road>)[_dryRoad, _wetRoad])
        {
            if (Race.Knowledge.Load(KeyOf(road.Topic, Info.PlayerCar.Path), TrackJson.Default.TrackPaceDocument) is not { Seconds: { } seconds, Work: { } work }
                || seconds.Length != steps || work.Length != steps || !seconds.All(step => step > 0)) continue;
            var lap = new TrackLap(Length / steps, seconds, work);
            road.Add(lap, lap);
        }
        NameAndTime();
    }

    private void Recall(TrackDocument known)
    {
        var steps = TrackLap.StepsFor(Length);
        if (known.Shape.Count == 2 * TrackOutline.Points)
            _outline.Take([.. Enumerable.Range(0, TrackOutline.Points).Select(i => new TrackPoint(known.Shape[i], known.Shape[TrackOutline.Points + i]))]);
        _kept = Outline;
        _lane.Lines = known.PitLines;
        // An earlier version has taken the turns of an oval as they came. Then they are read from the shape, like those of a track that he has not driven.
        if (Outline.Count > 0 && TrackCorners.CurveOf(Outline, Length) is var curve
            && TrackCorners.Oval(curve, Length / steps, TrackCorners.Find(curve, Length / steps), Info.Track.TurnCount) is { } oval && oval.Count != known.Corners.Count) return;
        _bends = [.. known.Corners.Select(corner => new RoadBend(StepAt(corner.Start), StepAt(corner.Tightest), StepAt(corner.End), corner.Degrees))];
        _fromLastTime = [.. known.Corners.Select((corner, i) => new Corner
        {
            Number = i + 1, BrakingStart = corner.Braking, Entry = LapPlace.Within(corner.Start), Apex = corner.Apex, Exit = corner.Exit,
            Left = corner.Degrees > 0, Turn = MathF.Abs(corner.Degrees), ApexSpeed = corner.ApexSpeed, Slows = corner.Slows,
        })];
        _restsOn = known.Laps;
        Ready = _recalled = _bends.Count > 0;

        int StepAt(float place) => (int)MathF.Round(place * steps);
    }

    public override void Store()
    {
        if (Info.Track.Key.Length == 0 || !(Length > 0)) return;
        // A draft is not kept: it can be any lap.
        foreach (var road in (ReadOnlySpan<Road>)[_dryRoad, _wetRoad])
        {
            if (road is not { Normal: { } normal, Laps.Count: > 0 } || Info.PlayerCar.Path.Length == 0) continue;
            var pace = new TrackPaceDocument([.. normal.Seconds.Select(seconds => MathF.Round(seconds, 4))], normal.Work) { GameBuild = Info.GameBuild };
            Race.Knowledge.Save(KeyOf(road.Topic, Info.PlayerCar.Path), pace, TrackJson.Default.TrackPaceDocument);
        }
        var restsOn = Math.Max(_laps.Count, _restsOn);
        if (restsOn == 0 && Outline.Count == 0 && float.IsNaN(PitEntry) && float.IsNaN(PitExit)) return;
        // More laps than the corners in use rest on: next time these are better.
        var (bends, corners) = restsOn == 0 ? ([], []) : _laps.Count <= _restsOn ? (_bends, Corners)
            : (_found, TrackCorners.Drive(_found, (RoadNow.Normal ?? _dryRoad.Normal ?? _wetRoad.Normal)!));
        float[] shape = [.. Outline.Select(point => MathF.Round(point.X, 1)), .. Outline.Select(point => MathF.Round(point.Y, 1))];
        var known = new TrackDocument(Length, restsOn, [.. corners.Select((corner, i) => Kept(corner, bends[i]))], shape, _lane.Lines) { GameBuild = Info.GameBuild };
        KeepOthers(known);
        Race.Knowledge.Save(KeyOf("track"), known, TrackJson.Default.TrackDocument);
    }

    private KeptCorner Kept(Corner corner, in RoadBend bend)
    {
        var steps = (float)TrackLap.StepsFor(Length);
        return new KeptCorner(Place(bend.Start / steps), Place(bend.Tightest / steps), Place(bend.End / steps), MathF.Round(bend.Degrees, 1),
            Place(corner.BrakingStart), Place(corner.Apex), MathF.Round(corner.ApexSpeed, 2), Place(corner.Exit), corner.Slows);

        static float Place(float place) => MathF.Round(place, 5);
    }
}
