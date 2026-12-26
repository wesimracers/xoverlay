using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>One line of the standings.</summary>
public struct StandingRow
{
    public int Car;
    /// <summary>From 1. When the game has no class positions yet: ordered by laps and distance.</summary>
    public int ClassPosition;
    public int Position;
    /// <summary>Seconds behind <see cref="ClassTable.Leader"/>, NaN when unknown. Outside of races: how much slower the best lap is.</summary>
    public float GapToLeader;
    /// <summary>Seconds behind the car one place ahead in class, NaN for the first one, and when that car has fallen behind in the pits and the game has not said so yet.</summary>
    public float Interval;
    /// <summary>Whole laps behind the class leader, and behind the car one place ahead. When above 0, show laps instead of seconds.</summary>
    public int LapsDown, IntervalLaps;
    /// <summary>Places gained (+) or lost (-) since qualifying, or since the green flag when there was no qualifying. Null when neither is known, for example after joining late.</summary>
    public int? PlacesGained;
}

public sealed class ClassTable
{
    internal StandingRow[] Buffer = new StandingRow[16];

    public int ClassId { get; internal set; }
    public string Name { get; internal set; } = "";
    public int Count { get; internal set; }
    /// <summary>Strength of field from the iRatings, as iRacing works it out: weak drivers count more than strong ones. -1 when unknown.</summary>
    public int StrengthOfField { get; internal set; } = -1;
    /// <summary>As they really are, see <see cref="StandingsBoard"/>.</summary>
    public ReadOnlySpan<StandingRow> Rows => Buffer.AsSpan(0, Count);
    /// <summary>The car all gaps are counted from, -1 without one: the first one, or who has really taken over since that one has stopped or spun. iRacing changes places only at the line, up to a lap later.</summary>
    public int Leader { get; internal set; } = -1;

    /// <summary>Higher = faster; the reference lap decides when the game gives no speeds.</summary>
    internal int Speed;
    internal float ReferenceLap = float.NaN;
    /// <summary>Cars the strength was worked out for.</summary>
    internal int Rated = -1;
    /// <summary>The lap its first car is on, or the laps it has done when it has finished. 0 outside of races.</summary>
    public int LeaderLap { get; internal set; }

    internal void Take(ClassTable other)
    {
        (ClassId, Name, StrengthOfField, Leader, LeaderLap, Speed, ReferenceLap) = (other.ClassId, other.Name, other.StrengthOfField, other.Leader, other.LeaderLap, other.Speed, other.ReferenceLap);
        if (Buffer.Length < other.Count) Buffer = new StandingRow[other.Buffer.Length];
        other.Rows.CopyTo(Buffer);
        Count = other.Count;
    }
}

/// <summary>
/// The order in every class, for everybody who shows or says a place. LMU and rFactor 2 say it as it is. iRacing counts places only at the
/// line: whoever stops behind it would be told for most of a lap that he still leads. So there the road decides from the green light until a
/// car has finished. Gap and interval keep the method of the old app, which is correct: the game's own time behind
/// the leader where it exists. iRacing measures that time at the line, for a certain lap, and only times of the same lap may be
/// compared: with a time of the leader's next lap a GT3 car would be off by what a GT3 lap takes longer than a GTP lap.
/// Whoever has been in the pits, has spun or crawls since then is no longer where that time says, nor is whoever would be closer to the leader
/// than the car in front of him: until his next time at the line we measure ourselves how long ago the car ahead was where he is now. LMU and
/// rFactor 2 only guess the time: there we always measure, five times a second, and in iRacing too when the driver wants live gaps.
/// </summary>
public sealed class StandingsBoard : RaceModule
{
    /// <summary>Seconds between two looks, between the line and the game's new time, and until a new place or lap difference counts.</summary>
    private const double Every = 0.14, LatestTime = 5, SteadyPlace = 2, SteadyLaps = 1, UntilPlaced = 10;
    private const float SideBySide = 1;
    /// <summary>Metres, the length of a car. Whose nose is not farther ahead than this has not passed yet: side by side nobody can read who is in front.</summary>
    private const float Passed = 5;
    /// <summary>Seconds. Whoever stands still for longer than this is not at a pit stop.</summary>
    private const float LongestStop = 90;
    /// <summary>Seconds behind his own pace since the line. A mistake or traffic costs less.</summary>
    private const float Late = 2;
    /// <summary>Laps for which the times at the line are remembered.</summary>
    private const int KeptLaps = 8;
    private readonly List<ClassTable> _classes = new(8), _shown = new(8);
    private readonly Entry[] _cars = new Entry[Frame.MaxCars];
    /// <summary>For each lap of each car the game's time behind the leader, and when it was at the line (session time).</summary>
    private readonly (float Behind, double At)[] _atLine = new (float, double)[Frame.MaxCars * KeptLaps];
    private RaceInfo? _info;
    private double _next;
    /// <summary>The game has said who is where.</summary>
    private bool _gavePlaces;
    /// <summary>The table for the driver was made in the race, after the green flag.</summary>
    private bool _isOfTheRace;
    /// <summary>How often the first car of his class was at the line since he was there himself.</summary>
    private int _beats;

    public StandingsBoard(RaceState race) : base(race) => Reset();

    /// <summary>Fastest class first. Pace car and spectators are left out. A class whose cars have all left stays, with a Count of 0.</summary>
    public ReadOnlySpan<ClassTable> Classes => CollectionsMarshal.AsSpan(_classes);
    /// <summary>The player's class, null when unknown.</summary>
    public ClassTable? Mine { get; private set; }

    /// <summary>
    /// The table for the driver. In a race it stands still: places, gaps and intervals are those of the moment when HIS car came over the line, all of
    /// them measured then, and nothing moves until it comes there again. Outside of a race, and when he has finished, it is as it is now.
    /// </summary>
    public ReadOnlySpan<ClassTable> Shown => CollectionsMarshal.AsSpan(_shown);

    /// <summary>When a car has last won (above 0) or lost (below 0) places in the table for the driver, on our clock.</summary>
    public (double At, int Places) MovedIn(int car) => (_cars[car].MovedAt, _cars[car].Moved);

    /// <summary>The place of a car in its class, 0 when nobody knows. Not the same as in the frame, which holds what the game said last.</summary>
    public int PlaceOf(int car) => (uint)car < (uint)_cars.Length ? _cars[car].ClassPlace : 0;

    /// <summary>Its place in class on the grid, 0 when nobody knows: we came later.</summary>
    public int StartOf(int car) => _cars[car].Start;

    /// <summary>Row of a car, or false when it is not classified.</summary>
    public bool TryRow(int car, out StandingRow row)
    {
        foreach (var table in _classes)
            foreach (ref readonly var candidate in table.Rows)
                if (candidate.Car == car)
                {
                    row = candidate;
                    return true;
                }
        row = default;
        return false;
    }

    /// <summary>Its place among the cars of all classes, by the same rules, 0 when nobody knows.</summary>
    public int PlaceInAll(int car)
    {
        if (!TryRow(car, out var own) || own.Position <= 0) return 0;
        StandingRow[] rows = [.. _classes.SelectMany(static table => table.Rows.ToArray()).OrderBy(static row => row.Position > 0 ? row.Position : int.MaxValue)];
        var before = Array.FindIndex(rows, row => row.Car == car);
        FollowTheRoad(rows);
        return own.Position + Array.FindIndex(rows, row => row.Car == car) - before;
    }

    public override void Reset()
    {
        _classes.Clear();
        _shown.Clear();
        (Mine, _info, _next, _gavePlaces, _isOfTheRace, _beats) = (null, null, 0, false, false, 0);
        for (var car = 0; car < _cars.Length; car++) Forget(car);
    }

    public override void Forget(int car)
    {
        _cars[car] = Entry.New;
        _atLine.AsSpan(car * KeptLaps, KeptLaps).Fill((float.NaN, double.NaN));
    }

    public override void Update()
    {
        if (Race.Now < _next) return;
        _next = Race.Now + Every;
        // Some seconds after the driver has left his car behind the line iRacing has no places any more, while others still drive home. Then the last table is the result.
        var gives = GivesPlaces();
        if (_gavePlaces && !gives && Race.Session is { IsRace: true, Phase: >= SessionPhase.Checkered }) return;
        _gavePlaces |= gives;
        var news = !ReferenceEquals(_info, Info);
        if (news) FindClasses();
        Mine = Info.Driver(Race.Me) is { } me ? TableOf(me.ClassId) : null;
        foreach (var table in _classes) table.Count = 0;
        foreach (ref var entry in _cars.AsSpan()) (entry.WasPlaced, entry.ClassPlace) = (entry.ClassPlace, 0);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            if (Info.Driver(car) is not { IsPaceCar: false, IsSpectator: false } driver) continue;
            Follow(car);
            ref readonly var sample = ref Frame.Cars[car];
            // He himself is there from the start, also while he still sits in the garage. And in a lone qualifying nobody else is ever on his road.
            // if (sample.InWorld || sample.ClassPosition > 0 || sample.Position > 0 || car == Race.Me) Insert(TableOf(driver.ClassId)!, car);  // 261226-111726 CLA
            if (sample.InWorld || sample.ClassPosition > 0 || sample.Position > 0 || car == Race.Me || Race.Session.Alone) Insert(TableOf(driver.ClassId)!, car);  // 261226-111726 CLA
        }
        foreach (var table in _classes)
        {
            Fill(table);
            if (news || table.Rated != table.Count) (table.StrengthOfField, table.Rated) = (StrengthOf(table), table.Count);
        }
        Show();
    }

    // ---- what the driver sees ----

    /// <summary>Makes the table for the driver anew when it is time for it.</summary>
    private void Show()
    {
        var racing = Race.Session is { IsRace: true, Phase: >= SessionPhase.Racing };
        var stands = racing && !Race.Settings.LiveGaps && !(Race.Me >= 0 && Race.Laps[Race.Me].Finished);
        if (stands && _isOfTheRace && !IsHisLine()) return;
        while (_shown.Count < _classes.Count) _shown.Add(new ClassTable());
        if (_shown.Count > _classes.Count) _shown.RemoveRange(_classes.Count, _shown.Count - _classes.Count);
        for (var i = 0; i < _classes.Count; i++)
        {
            _shown[i].Take(_classes[i]);
            if (stands) Measure(_shown[i]);
            foreach (ref readonly var row in _shown[i].Rows)
            {
                ref var car = ref _cars[row.Car];
                if (racing && _isOfTheRace && car.ShownPlace > 0 && row.ClassPosition != car.ShownPlace) (car.MovedAt, car.Moved) = (Race.Now, car.ShownPlace - row.ClassPosition);
                car.ShownPlace = row.ClassPosition;
            }
        }
        _isOfTheRace = racing;
    }

    /// <summary>
    /// His car has just come over the line, in the pit lane too. While he stands in the pits, watches or is out he never comes there, and the table would
    /// stay as it was for the rest of the race: then the first car of his class sets the beat.
    /// </summary>
    private bool IsHisLine()
    {
        var me = Race.Me;
        if (me >= 0 && _cars[me].CrossedAt == Race.Now)
        {
            _beats = 0;
            return true;
        }
        var first = (Mine is { Count: > 0 } mine ? mine : _classes.Find(static table => table.Count > 0))?.Leader ?? -1;
        if (first < 0 || _cars[first].CrossedAt != Race.Now) return false;
        // Whoever is being lapped sees him there twice before he comes himself.
        return ++_beats > 2 || me < 0 || !Frame.Cars[me].InWorld || Race.Pits[me].Still > LongestStop;
    }

    /// <summary>Everything from one moment, so that the columns fit each other: who is a second behind the car ahead has a second more to the leader than that one.</summary>
    private void Measure(ClassTable table)
    {
        var rows = table.Buffer.AsSpan(0, table.Count);
        if (rows.Length > 0) table.Leader = rows[0].Car;
        for (var i = 1; i < rows.Length; i++)
        {
            ref var row = ref rows[i];
            ref readonly var next = ref rows[i - 1];
            (row.LapsDown, row.GapToLeader) = (Laps(row.Car, table.Leader), LiveGap(row.Car, table.Leader));
            (row.IntervalLaps, row.Interval) = (Laps(row.Car, next.Car), LiveGap(row.Car, next.Car));
            var gap = i == 1 ? 0 : next.GapToLeader;
            if (row.LapsDown > 0 || next.LapsDown > 0 || float.IsNaN(row.GapToLeader) || float.IsNaN(gap)) continue;
            // Of two side by side the one that has the place may be a metre behind.
            row.GapToLeader = Math.Max(row.GapToLeader, gap);
            row.Interval = row.GapToLeader - gap;
        }

        int Laps(int car, int ahead) => _cars[ahead].Distance - _cars[car].Distance is >= 1 and var laps ? (int)laps : 0;
    }

    private bool GivesPlaces()
    {
        foreach (ref readonly var car in Frame.Cars.AsSpan())
            if (car.ClassPosition > 0 || car.Position > 0) return true;
        return false;
    }

    // ---- classes ----

    private void FindClasses()
    {
        _info = Info;
        foreach (var driver in Info.Drivers)
        {
            if (driver is not { IsPaceCar: false, IsSpectator: false }) continue;
            var table = TableOf(driver.ClassId);
            if (table is null) _classes.Add(table = new ClassTable { ClassId = driver.ClassId });
            (table.Name, table.Speed) = (driver.ClassName, driver.ClassSpeed);
            table.ReferenceLap = float.MinNumber(table.ReferenceLap, driver.ReferenceLap);
        }
        _classes.Sort(static (a, b) => a.Speed != b.Speed ? b.Speed.CompareTo(a.Speed) : a.ReferenceLap.Equals(b.ReferenceLap) ? a.ClassId.CompareTo(b.ClassId) : a.ReferenceLap < b.ReferenceLap || float.IsNaN(b.ReferenceLap) ? -1 : 1);
    }

    private ClassTable? TableOf(int classId)
    {
        foreach (var table in _classes)
            if (table.ClassId == classId) return table;
        return null;
    }

    private int StrengthOf(ClassTable table)
    {
        const float scale = 2308.3121f;     // 1600 / ln 2
        var (sum, rated) = (0f, 0);
        foreach (ref readonly var row in table.Rows)
        {
            if (Info.Driver(row.Car) is not { Rating: > 0 } driver) continue;
            sum += MathF.Exp(-driver.Rating / scale);
            rated++;
        }
        return rated == 0 ? -1 : (int)MathF.Round(scale * MathF.Log(rated / sum));
    }

    // ---- order ----

    private void Insert(ClassTable table, int car)
    {
        if (table.Count == table.Buffer.Length) Array.Resize(ref table.Buffer, table.Count * 2);
        var at = table.Count++;
        for (; at > 0 && IsAhead(car, table.Buffer[at - 1].Car); at--) table.Buffer[at] = table.Buffer[at - 1];
        table.Buffer[at] = new StandingRow { Car = car };
    }

    /// <summary>The game's word first. Cars it has not placed come after the others: before the start as they stand on the grid, in a race by distance, else by best lap.</summary>
    private bool IsAhead(int car, int other)
    {
        ref readonly var mine = ref Frame.Cars[car];
        ref readonly var theirs = ref Frame.Cars[other];
        var (a, b) = (PlaceOf(mine), PlaceOf(theirs));
        if (a != b) return a < b;
        if (GridPlace(car) is var start && GridPlace(other) is var otherStart && start != otherStart) return start < otherStart;
        if (Race.Session.IsRace && Waits(mine) != Waits(theirs)) return Waits(theirs);
        if (Race.Session.IsRace) return _cars[car].Distance > _cars[other].Distance || double.IsNaN(_cars[other].Distance);
        return Race.Laps.BestOf(car) < Race.Laps.BestOf(other) || float.IsNaN(Race.Laps.BestOf(other));
    }

    /// <summary>
    /// On the way to the green flag iRacing gives no places, but its list of the grid is there. Whoever stands in his box then is not in front because it lies near the line: he was
    /// shown as first of his class and had qualified seventh. Nobody knows it: the highest number.
    /// </summary>
    private int GridPlace(int car) => Race.Session is { IsRace: true, Phase: < SessionPhase.Racing } && Info.QualifyingClassPosition.TryGetValue(car, out var place) && place > 0 ? place : int.MaxValue;

    /// <summary>
    /// He starts from the pits and has not set off yet. Where the boxes lie behind the line he is farther on than the whole grid: at four of five
    /// real starts such a car led for the first seconds, with twenty places won.
    /// </summary>
    private bool Waits(in CarSample sample) => sample is { LapsCompleted: < 0, OnPitRoad: true } && Race.Session.Phase >= SessionPhase.Racing;

    /// <summary>
    /// The cars that are still racing change places among themselves, the others keep the place that the game gives them. The order of the
    /// last look counts until somebody is clearly ahead, so two cars side by side do not change places all the time. Who has just taken the flag is still
    /// one of them: iRacing needs four seconds for his place, and so long it would be the one from before his last lap.
    /// </summary>
    /// <param name="rows">In the order of the game.</param>
    private void FollowTheRoad(Span<StandingRow> rows)
    {
        if (Frame.Sim != Sim.IRacing || Race.Session is not { IsRace: true, Phase: >= SessionPhase.Racing }) return;
        Span<int> slots = stackalloc int[rows.Length], cars = stackalloc int[rows.Length];
        var racing = 0;
        for (var i = 0; i < rows.Length; i++)
            if (IsOnTheRoad(rows[i].Car)) (slots[racing], cars[racing++]) = (i, rows[i].Car);
        var ahead = Passed / (Info.Track.LengthMetres > 0 ? Info.Track.LengthMetres : 4000);
        for (var i = 1; i < racing; i++)
            for (var at = i; at > 0; at--)
            {
                var (first, second) = (cars[at - 1], cars[at]);
                var margin = _cars[first].WasPlaced > 0 && _cars[second].WasPlaced > 0 && _cars[second].WasPlaced < _cars[first].WasPlaced ? -ahead : ahead;
                if (Race.Laps[first].Finished || Race.Laps[second].Finished ? AtTheFlag(second).CompareTo(AtTheFlag(first)) <= 0 : !(_cars[second].Distance > _cars[first].Distance + margin)) break;
                (cars[at - 1], cars[at]) = (second, first);
            }
        for (var i = 0; i < racing; i++) rows[slots[i]].Car = cars[i];
    }

    /// <summary>Laps he has raced, for whoever has finished the full ones: the last one comes into the book seconds later. The first at the line is ahead.</summary>
    private (double Laps, double Before) AtTheFlag(int car)
    {
        ref readonly var entry = ref _cars[car];
        if (!Race.Laps[car].Finished) return (entry.Distance, 0);
        var rest = entry.LapFraction > 0 ? Race.Curves.Seconds(car, entry.LapFraction, 1).Value : 0;
        return (Math.Ceiling(entry.Distance - 0.1), -entry.SeenAt - (rest > 0 ? rest : 0));
    }

    /// <summary>
    /// Its place is the one on the road. Once somebody has won, a car that has gone home stands as far as it has come, and whoever takes the flag is
    /// ahead of it. Of one that has gone while nobody looked only the game knows whether it had finished.
    /// </summary>
    private bool IsOnTheRoad(int car) => !double.IsNaN(_cars[car].Distance) && !Waits(Frame.Cars[car])
        && (Race.Laps[car].Finished ? Frame.SessionTime - _cars[car].SeenAt < UntilPlaced : Frame.Cars[car].InWorld || (!double.IsNaN(Race.Session.WonAt) && !Race.Session.MissedTheEnd && !_cars[car].GoneUnseen));

    private static int PlaceOf(in CarSample sample) => sample.ClassPosition > 0 ? sample.ClassPosition : sample.Position > 0 ? sample.Position : int.MaxValue;

    private void Fill(ClassTable table)
    {
        var rows = table.Buffer.AsSpan(0, table.Count);
        var racing = Race.Session is { IsRace: true, Phase: >= SessionPhase.Racing };
        table.LeaderLap = 0;
        // The places the game gives, in their order: some may be missing, for cars that nobody sees.
        for (var i = 0; i < rows.Length; i++)
        {
            var car = rows[i].Car;
            rows[i].ClassPosition = Frame.Cars[car].ClassPosition is > 0 and var place ? place : GridPlace(car) is < int.MaxValue and var start ? start : i == 0 ? 1 : Math.Max(i, rows[i - 1].ClassPosition) + 1;
            _cars[car].Measured = false;
        }
        FollowTheRoad(rows);
        var leader = table.Leader = rows.Length == 0 ? -1 : racing ? LeaderOf(rows) : rows[0].Car;
        // Who has finished has done that many laps, whatever the game goes on counting.
        if (racing && leader >= 0) table.LeaderLap = Race.Laps[leader] is { Finished: true, All: [.., var last] } ? last.Number : Math.Max(0, Frame.Cars[leader].Lap);
        for (var i = 0; i < rows.Length; i++)
        {
            ref var row = ref rows[i];
            ref readonly var sample = ref Frame.Cars[row.Car];
            row.Position = sample.Position;
            _cars[row.Car].ClassPlace = row.ClassPosition;
            (row.GapToLeader, row.Interval) = (float.NaN, float.NaN);
            if (racing) PlacesOf(ref row, sample);
            if (racing && row.Car != leader)
            {
                (row.LapsDown, row.GapToLeader) = (LapsBetween(row.Car, leader), Behind(row.Car, leader));
                if (Frame.Sim == Sim.IRacing && !Race.Settings.LiveGaps) KeepInOrder(rows[..(i + 1)], leader);
            }
            else if (i > 0 && !Race.Session.IsRace) (row.GapToLeader, row.Interval) = (Race.Laps.BestOf(row.Car) - Race.Laps.BestOf(leader), Race.Laps.BestOf(row.Car) - Race.Laps.BestOf(rows[i - 1].Car));
        }
        for (var i = 1; racing && i < rows.Length; i++)
        {
            rows[i].Interval = Behind(rows[i].Car, rows[i - 1].Car);
            rows[i].IntervalLaps = (int)(rows[i].Interval / Race.Pace.LapOf(rows[i].Car));
        }
    }

    /// <summary>
    /// The places are those on the road, and the times of two cars can be a lap apart. Where the last one of these would be closer to the leader than the car
    /// in front of him, both are measured, and so on upwards until it is right. Of a car that is out of sight the time at the line is all there is.
    /// </summary>
    private void KeepInOrder(Span<StandingRow> rows, int leader)
    {
        for (var i = rows.Length - 1; i > 0 && rows[i].GapToLeader < rows[i - 1].GapToLeader; i--)
        {
            foreach (ref var row in rows[(i - 1)..(i + 1)])
            {
                ref var car = ref _cars[row.Car];
                if (car.Measured) continue;
                car.Measured = true;
                if (Behind(row.Car, leader) is var gap && !float.IsNaN(gap)) row.GapToLeader = gap;
                else car.Measured = false;
            }
        }
    }

    private int LeaderOf(ReadOnlySpan<StandingRow> rows)
    {
        var leader = rows[0].Car;
        if (!HasLost(leader, _cars[leader].Newest)) return leader;
        foreach (ref readonly var row in rows)
            if (_cars[row.Car].Distance > _cars[leader].Distance) leader = row.Car;
        return leader;
    }

    /// <summary>Places since the start, and news of every place that has lasted two seconds.</summary>
    private void PlacesOf(ref StandingRow row, in CarSample sample)
    {
        ref var car = ref _cars[row.Car];
        if (!car.StartKnown)
        {
            if (Info.QualifyingClassPosition.TryGetValue(row.Car, out var grid) && grid > 0) (car.Start, car.StartKnown) = (grid, true);
            else if (!Race.Session.SawStart || sample.LapsCompleted > 0) car.StartKnown = car.Start > 0;
            // iRacing places the cars up to a minute after the green flag, still in the order of the grid: that counts, not who is in front by then. Until it comes it is the order on the road.
            else if (car.Start == 0 || sample.ClassPosition > 0) (car.Start, car.StartKnown) = (sample.ClassPosition > 0 ? sample.ClassPosition : row.ClassPosition, sample.ClassPosition > 0);
        }
        if (car.Start > 0) row.PlacesGained = car.Start - row.ClassPosition;
        if (sample.ClassPosition > 0 && car.Place.Take(row.ClassPosition, Race.Now, SteadyPlace, out var before))
            Race.Events.Add(row.ClassPosition < before ? RaceEventKind.PositionGained : RaceEventKind.PositionLost, row.Car, value: row.ClassPosition, before: before);
    }

    // ---- gaps ----

    /// <summary>Distance raced, where the car was last seen, and the game's times at the line.</summary>
    private void Follow(int car)
    {
        ref readonly var sample = ref Frame.Cars[car];
        ref var entry = ref _cars[car];
        var (finished, place, seenAt) = (Race.Laps[car].Finished, entry.LapFraction, entry.SeenAt);
        entry.GoneUnseen = !sample.InWorld && (entry.GoneUnseen || Race.Session.Away > 0);
        if (finished && Race.Laps[car].All is [.., var last] && last.EndedAt > Race.Session.WonAt - 2)
        {
            // The game goes on counting after the flag, but that is no part of the race. Of a finish that nobody saw the time is only worked out.
            (entry.Distance, entry.LapFraction, entry.SeenAt) = (last.Number, 0, (last.Marks & LapMarks.Incomplete) == 0 ? last.EndedAt : double.NaN);
            if (sample.LapsCompleted > last.Number) return;
        }
        else if (!sample.InWorld)
        {
            entry.SeenAt = double.NaN;
            if (sample.LapsCompleted >= 0) entry.Distance = double.MaxNumber(entry.Distance, sample.LapsCompleted);
        }
        // He had finished before anybody looked. Where he is now has nothing to do with it.
        else if (finished && double.IsNaN(entry.Distance)) (entry.Distance, entry.SeenAt) = (sample.LapsCompleted, double.NaN);
        // The last lap is in the book some seconds after the flag. Until then the car stays where it was before the line.
        else if (!finished) (entry.Distance, entry.LapFraction, entry.SeenAt) = (Raced(ref entry, sample), Math.Min(sample.LapFraction, PaceCurves.JustBefore), sample.SeenAt);
        if (place > 0.5f && entry.LapFraction < 0.5f && LapPlace.Way(place, entry.LapFraction) > 0) entry.CrossedAt = Race.Now;
        if (Frame.Sim != Sim.IRacing || sample.LapsCompleted < 0) return;

        // The game shows the time of a lap some seconds after the line. Until then it is that of the lap before.
        var time = sample.TimeBehindLeader;
        if (sample.LapsCompleted != entry.Lap)
        {
            // Laps that nobody saw: what is remembered from before them says nothing about now.
            if (sample.LapsCompleted > entry.Lap + 1) entry.Newest = -1;
            // The line may have come while nobody looked.
            var ago = Race.Session.Away > 0 ? float.MaxNumber(0, Race.Curves.Seconds(car, 0, sample.LapFraction).Value) : 0;
            (entry.Lap, entry.LapAt, entry.LineAt, entry.OldTime) = (sample.LapsCompleted, Race.Now - ago, Frame.SessionTime - ago, time);
        }
        entry.Newest = Math.Min(entry.Newest, entry.Lap);
        var isLate = sample.InWorld && !finished && Frame.SessionTime - entry.LineAt - Race.Curves.Seconds(car, 0, sample.LapFraction).Value > Late;
        // Whoever has not come as far as at his pace while nobody looked has perhaps been in the pits. In the first laps the pace is only an estimate.
        var kept = Late + (Race.Session.Away * 0.05);
        if (isLate || (Race.Session.Away > 0 && !(Math.Abs(sample.SeenAt - seenAt - Race.Curves.Seconds(car, place, sample.LapFraction).Value) < kept))) entry.LateAt = Frame.SessionTime;
        if (time is not (>= 0 and < float.PositiveInfinity) || entry.Lap < 1 || (time == entry.OldTime && Race.Now - entry.LapAt < LatestTime)) return;
        for (var lap = Math.Max(entry.Newest + 1, entry.Lap - KeptLaps + 1); lap < entry.Lap; lap++) AtLine(car, lap) = (float.NaN, double.NaN);
        AtLine(car, entry.Lap) = (time, entry.LineAt);
        entry.Newest = entry.Lap;
    }

    /// <summary>iRacing sometimes begins the new lap of a car one frame before or after it counts the old one: for that moment it would be a lap away from itself.</summary>
    private double Raced(ref Entry entry, in CarSample sample)
    {
        var distance = sample.RaceDistance;
        var jump = Math.Round(distance - entry.Distance);
        if (Math.Abs(jump) == 1 && Race.Now - entry.SureAt < 1) return distance - jump;
        entry.SureAt = Race.Now;
        return distance;
    }

    private ref (float Behind, double At) AtLine(int car, int lap) => ref _atLine[(car * KeptLaps) + (lap % KeptLaps)];

    /// <summary>It is in the pits, or has been there or lost time on the road since it was at the line on this lap.</summary>
    private bool HasLost(int car, int lap) => Race.Pits[car] is var pits && (pits.IsIn || (lap >= 1 && double.MaxNumber(pits.LeftAt, _cars[car].LateAt) >= AtLine(car, lap).At));

    /// <summary>Seconds a car is behind another one of its class in the race, whole laps included. NaN when unknown, and when it is in front by now.</summary>
    private float Behind(int car, int ahead)
    {
        ref readonly var mine = ref _cars[car];
        ref readonly var theirs = ref _cars[ahead];
        var lap = Math.Min(mine.Newest, theirs.Newest);
        if (!Race.Settings.LiveGaps && lap >= 1 && Math.Max(mine.Newest, theirs.Newest) - lap < KeptLaps && !mine.Measured && !theirs.Measured && !HasLost(car, lap) && !HasLost(ahead, lap))
        {
            var gap = AtLine(car, lap).Behind - AtLine(ahead, lap).Behind;
            if (gap > 0.05f) return gap;
        }
        return LiveGap(car, ahead);
    }

    /// <summary>The same as it is at this moment, whatever the driver wants to see in his table.</summary>
    public float LiveGap(int car, int ahead)
    {
        ref readonly var mine = ref _cars[car];
        ref readonly var theirs = ref _cars[ahead];
        var road = theirs.LapFraction - mine.LapFraction;
        if (road < 0) road += 1;
        var laps = (int)Math.Round(theirs.Distance - mine.Distance - road);
        var way = laps < 0 ? -Race.Curves.Seconds(car, theirs.LapFraction, mine.LapFraction).Value : Race.Curves.Seconds(car, mine.LapFraction, theirs.LapFraction).Value;
        // Every place counts for its own moment: between two timing tables of LMU and rFactor 2 only the player's car moves on, and at
        // the flag the race of a car stands still. A little below 0 the two are side by side and the game still has the old order.
        var seconds = (float)(mine.SeenAt - theirs.SeenAt) + way;
        if (laps >= 0) seconds = Since(car, ahead, seconds) + (laps == 0 ? 0 : laps * Race.Pace.LapOf(car));
        return seconds < -SideBySide ? float.NaN : Math.Max(0, seconds);
    }

    /// <summary>
    /// How long ago the car ahead was where this one is now. That is measured, and on the line it is just what the game says there. Only a
    /// car ahead that has lost time since, in the pits or in a spin, is nearer than that. Then the way to where it is now counts, as soon as
    /// it is shorter by more than such an estimate can be wrong; it takes over bit by bit, so the number does not jump.
    /// </summary>
    private float Since(int car, int ahead, float way)
    {
        ref readonly var mine = ref _cars[car];
        // LMU and rFactor 2 do not say how long a lap takes: until somebody has driven one there is only what was measured since the green flag.
        if (float.IsNaN(way)) return Race.Curves.Since(ahead, mine.LapFraction) + (float)(mine.SeenAt - Frame.SessionTime);
        var was = Race.Curves.WasAt(ahead, mine.LapFraction);
        // At the flag both stand on the line, and the winner may have come past it again since.
        if (!(was <= _cars[ahead].SeenAt) || Race.Laps[car].Finished) return way;
        var since = (float)(mine.SeenAt - was);
        var nearer = Math.Max(0, since - way);
        return since - Math.Clamp(1.5f * (nearer - (way * 0.05f) - 0.2f), 0, nearer);
    }

    private int LapsBetween(int car, int leader)
    {
        var laps = _cars[leader].Distance - _cars[car].Distance;
        // Counter and place can disagree for a moment at the line.
        if (!double.IsNaN(laps)) _cars[car].Down.Take(Math.Max(0, (int)Math.Floor(laps)), Race.Now, SteadyLaps, out _);
        return _cars[car].Down.Value;
    }

    private struct Entry
    {
        public static readonly Entry New = new() { CrossedAt = double.NegativeInfinity, MovedAt = double.NegativeInfinity, Distance = double.NaN, SureAt = double.NaN, LapFraction = float.NaN, SeenAt = double.NaN, OldTime = float.NaN, LateAt = double.NaN, Lap = -1, Newest = -1 };

        /// <summary>Our clock when it was last at the line, and when it last had another place in the table for the driver.</summary>
        public double CrossedAt, MovedAt;
        /// <summary>Its place in that table, and by how many places the last change was.</summary>
        public int ShownPlace, Moved;
        /// <summary>Laps raced as a decimal number; the last one known when the car is away, the final one after the flag.</summary>
        public double Distance;
        /// <summary>Our clock when the distance last fitted the one before.</summary>
        public double SureAt;
        /// <summary>Its place on the lap and the session time of it: at the line when it has finished, unknown when it is away.</summary>
        public float LapFraction;
        public double SeenAt;
        /// <summary>It is away, and nobody looked when it went.</summary>
        public bool GoneUnseen;
        public int Start;
        public bool StartKnown;
        /// <summary>His place in his class now, and at the look before.</summary>
        public int ClassPlace, WasPlaced;
        /// <summary>At this look the game's time does not fit the place of the car: ours counts.</summary>
        public bool Measured;
        public Steady<int> Place, Down;
        // ---- iRacing: the time behind the leader at the line ----
        /// <summary>The game's lap count, since when (our clock and session time), and the time it showed then.</summary>
        public int Lap;
        public double LapAt, LineAt;
        public float OldTime;
        /// <summary>The newest lap whose time is known, and when it was last seen behind its own pace (session time).</summary>
        public int Newest;
        public double LateAt;
    }
}
