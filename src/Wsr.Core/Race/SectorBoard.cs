using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A sector that the player has driven, as it was when he left it: what it was compared with is what counted then, and a new best lap changes nothing any more.</summary>
/// <param name="AgainstLap">Seconds more than on his best lap, NaN when there was none. The others: than his own best time in this sector, and than that of his class.</param>
public readonly record struct DrivenSector(int Sector, float Time, float AgainstLap, float AgainstBest, float AgainstClass);

/// <summary>Sector times of every car. Times are per sector, never added up, whatever the game does.</summary>
public sealed class SectorBoard(RaceState race) : RaceModule(race)
{
    public const int MaxSectors = 20;
    /// <summary>As many laps of a car as anybody can ask for at once.</summary>
    private const int LapsKept = 12;
    /// <summary>Sectors worth showing, and good laps of the player's class after which the choice is final: columns that change places while driving help nobody.</summary>
    private const int MostShown = 3, LapsToChoose = 10;
    /// <summary>Seconds: how far the sectors may be off the lap time, and how long a lap waits for its time.</summary>
    private const double Tolerance = 1, LongestWait = 12;
    private readonly CarSectors?[] _cars = new CarSectors?[Frame.MaxCars];
    private readonly Dictionary<int, float[]> _classes = [];
    private readonly int[] _shown = new int[MostShown];
    private int _shownCount, _lapsChosen;

    /// <summary>Timing sectors of this track, 0 when unknown.</summary>
    public int Count { get; private set; }
    /// <summary>The three longest sectors by mean time, in driving order: the ones worth showing.</summary>
    public ReadOnlySpan<int> Shown => _shown.AsSpan(0, _shownCount);

    /// <summary>
    /// Time of a sector on the car's latest finished lap, as soon as the game has published its time. NaN for the whole lap when a
    /// border was missed or the sectors do not add up to that time within one second; an older lap never takes its place. The
    /// Sectors overlay ranks cars by this lap: three on dry and three on wet tyres, or five of one kind. The player's row shows
    /// the running lap where it is known.
    /// </summary>
    public float Last(int car, int sector) => At(_cars[car]?.Last, sector);
    /// <summary>Time of a sector on one of the car's newest laps, by the number of the lap: so that two of them can be put side by side. NaN when a border was missed, or when it is too long ago.</summary>
    public float OfLap(int car, int lap, int sector) =>
        lap >= 0 && sector >= 0 && sector < Count && _cars[car] is { } sectors && sectors.KeptLaps[lap % LapsKept] == lap ? sectors.Kept[(lap % LapsKept * MaxSectors) + sector] : float.NaN;
    /// <summary>Time of a sector on the car's best lap. NaN when unknown. A lap counts only when its sectors add up to the game's lap time within one second.</summary>
    public float OnBestLap(int car, int sector) => At(_cars[car]?.OnBest, sector);
    /// <summary>The car's fastest time ever in this sector.</summary>
    public float Best(int car, int sector) => At(_cars[car]?.Best, sector);
    /// <summary>Fastest time in a class, or in all classes with -1.</summary>
    public float ClassBest(int classId, int sector) => At(_classes.GetValueOrDefault(classId), sector);
    /// <summary>Sum of the car's best sectors.</summary>
    public float Ideal(int car) => _cars[car] is { } sectors && Count > 0 ? SumOf(sectors.Best) : float.NaN;
    /// <summary>Sector times of the running lap, NaN for sectors not finished yet. While the car <see cref="Waits"/>: those of the lap that has just ended.</summary>
    public float Running(int car, int sector) => At(Waits(car) ? _cars[car]!.Done : _cars[car]?.Running, sector);
    /// <summary>The car has just crossed the line, and the game has not said yet what time that was and whether it counts.</summary>
    // public bool Waits(int car) => _cars[car] is { Waiting: true };  // 261231-193552 CLA
    public bool Waits(int car) => car >= 0 && _cars[car] is { Waiting: true };  // 261231-193552 CLA

    /// <summary>The sector in which the car is now, -1 = nobody knows.</summary>
    public int Current(int car) => (uint)car < (uint)_cars.Length && _cars[car] is { } sectors && sectors.Sector < Count ? sectors.Sector : -1;
    /// <summary>Seconds that the player is in his running sector, NaN when unknown. LMU begins the new lap a moment before it says that the last sector is over: in between it stands still.</summary>
    public float Elapsed => float.IsNaN(ElapsedNow) && Race.Me >= 0 && Current(Race.Me) == _mine ? _soFar : ElapsedNow;
    /// <summary>Seconds that he has lost in the running sector so far against his best lap, below 0 when he has won some. NaN without one.</summary>
    public float LostNow { get; private set; } = float.NaN;

    private float ElapsedNow
    {
        get
        {
            if (Race.Me < 0 || Current(Race.Me) is not (>= 0 and var now)) return float.NaN;
            // The new lap runs already while the time of the last one is still on its way.
            var left = Frame.Player.CurrentLapTime;
            for (var sector = 0; sector < now; sector++) left -= _cars[Race.Me]!.Running[sector];
            return left >= 0 ? left : float.NaN;
        }
    }

    private readonly DrivenSector[] _driven = new DrivenSector[MaxSectors];
    private int _drivenCount, _mine = -1;
    /// <summary>What the running sector will be compared with, taken when it begins, and how long he has been in it.</summary>
    private (float Lap, float Best, float Class) _measure;
    private float _soFar;
    /// <summary>The game has not said the exact time of the newest one yet: until then it is the one that we have seen.</summary>
    private bool _isRough;

    /// <summary>The sectors that the player has driven last, newest first, over the line too. They stay until newer ones push them out.</summary>
    public ReadOnlySpan<DrivenSector> Driven => _driven.AsSpan(0, _drivenCount);

    /// <summary>Notes the player's sector when he leaves it.</summary>
    private void FollowDriver()
    {
        var me = Race.Me;
        var now = me < 0 ? -1 : Current(me);
        var isNew = now != _mine;
        if (isNew)
        {
            // Towed, moved or seen again after a while: that was no whole sector.
            if (_mine >= 0 && now == (_mine + 1) % Count && _soFar > 0)
            {
                Array.Copy(_driven, 0, _driven, 1, _driven.Length - 1);
                _drivenCount = Math.Min(_drivenCount + 1, _driven.Length);
                _driven[0] = Against(_mine, _soFar);
                _isRough = true;
            }
            else _isRough = false;
            _mine = now;
            if (_isRough) TakeExact(me);
            _measure = now < 0 ? (float.NaN, float.NaN, float.NaN) : (OnBestLap(me, now), Best(me, now), ClassBest(Info.Driver(me)?.ClassId ?? -1, now));
        }
        else if (_isRough) TakeExact(me);
        if (isNew || now < 0) (_soFar, LostNow) = (float.NaN, float.NaN);
        if (now < 0 || float.IsNaN(ElapsedNow)) return;
        _soFar = ElapsedNow;
        // At the border itself the difference may still be that of the lap before.
        if (isNew) return;
        var lost = Race.Delta.IsStandIn(DeltaAgainst.SessionBest) ? float.NaN : Race.Delta.Against(DeltaAgainst.SessionBest);
        for (var done = 0; done < now; done++) lost -= Running(me, done) - OnBestLap(me, done);
        LostNow = lost;

        void TakeExact(int me)
        {
            const float same = 0.6f;
            var (sector, rough) = (_driven[0].Sector, _driven[0].Time);
            // After the line the time of the last one stands with the finished lap.
            var exact = Running(me, sector);
            if (float.IsNaN(exact) && !Waits(me)) exact = Last(me, sector);
            if (!(MathF.Abs(exact - rough) < same)) return;
            var old = _driven[0];
            _driven[0] = old with { Time = exact, AgainstLap = old.AgainstLap + (exact - rough), AgainstBest = old.AgainstBest + (exact - rough), AgainstClass = old.AgainstClass + (exact - rough) };
            _isRough = false;
        }

        DrivenSector Against(int sector, float time) => new(sector, time, time - _measure.Lap, time - _measure.Best, time - _measure.Class);
    }

    public override void Reset()
    {
        (_drivenCount, _mine, _soFar, _isRough, LostNow) = (0, -1, float.NaN, false, float.NaN);
        foreach (var car in _cars) car?.Clear();
        _classes.Clear();
        (Count, _shownCount, _lapsChosen) = (0, 0, 0);
    }

    public override void Forget(int car) => _cars[car]?.Clear();

    public override void Update()
    {
        var starts = Info.Track.SectorStarts;
        var byPlace = starts.Count is > 1 and <= MaxSectors;
        Count = byPlace ? starts.Count : Frame.Sim is Sim.LeMansUltimate or Sim.RFactor2 ? 3 : 0;
        if (Count == 0) return;
        if (_shownCount == 0) ChooseByLength(starts);
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (Info.Driver(car) is not { IsPaceCar: false } driver) continue;
            var sectors = _cars[car] ??= new CarSectors();
            if (byPlace) FollowPlaces(car, sectors, sample, starts);
            else if (sample.InWorld) FollowGame(sectors, sample, driver.ClassId);
            if (sample.OnPitRoad && sectors.Sector >= 0) sectors.Pits |= 1 << sectors.Sector;
            if (sectors.Waiting) Check(car, sectors, driver.ClassId);
            else if (Race.Laps[car].All.Length > sectors.Laps)
            {
                // Nobody has seen how this lap ended.
                sectors.Laps = Race.Laps[car].All.Length;
                Array.Fill(sectors.Last, float.NaN);
            }
        }
        FollowDriver();
    }

    // ---- following a car ----

    /// <summary>iRacing: we measure every border ourselves.</summary>
    private void FollowPlaces(int car, CarSectors sectors, in CarSample sample, IReadOnlyList<float> starts)
    {
        if (!sample.InWorld) return;
        // It may have stood in the garage meanwhile, or be a lap further: the running sector has no beginning any more.
        if (!(sample.SeenAt - sectors.SeenAt < LapBook.Unseen)) sectors.Sector = -1;
        sectors.SeenAt = sample.SeenAt;
        // In driving order: after a hiccup of the game the last border and the line can both lie behind the car at once. The border
        // it has passed last cannot be the next one again, though a picture taken exactly on it would say so.
        var from = sectors.Sector;
        for (var i = 1; i <= Count; i++)
        {
            var border = (from + i) % Count;
            if (border == from || !Race.Passed(car, starts[border], out var at)) continue;
            var before = border == 0 ? Count - 1 : border - 1;
            if (sectors.Sector == before) sectors.Running[before] = (float)(at - sectors.Since);
            // A border was missed or the car was moved: this lap has no sectors any more.
            else Array.Fill(sectors.Running, float.NaN);
            (sectors.Sector, sectors.Since) = (border, at);
            if (border == 0) FinishLap(sectors, at);
        }
    }

    /// <summary>LMU and rFactor 2 measure sector 1 and 2; the third is what is left of the lap time. They also remember the best lap from before we came.</summary>
    private void FollowGame(CarSectors sectors, in CarSample sample, int classId)
    {
        if (sample.Sector == 0 && sectors.Sector == 2) FinishLap(sectors, sample.SeenAt);
        if (sample.Sector >= 0) sectors.Sector = sample.Sector;
        if (sectors.Sector >= 1) sectors.Running[0] = sample.RunningSectors.One;
        if (sectors.Sector == 2) sectors.Running[1] = sample.RunningSectors.Two;
        var (one, two) = sample.BestLapSectors;
        if (!(sample.BestLap < sectors.BestLap) || !(sample.BestLap - one - two > 0)) return;
        (sectors.OnBest[0], sectors.OnBest[1], sectors.OnBest[2], sectors.BestLap) = (one, two, sample.BestLap - one - two, sample.BestLap);
        for (var i = 0; i < Count; i++) Improve(sectors, classId, i, sectors.OnBest[i]);
    }

    private void FinishLap(CarSectors sectors, double at)
    {
        (sectors.Done, sectors.Running) = (sectors.Running, sectors.Done);
        Array.Fill(sectors.Running, float.NaN);
        (sectors.Waiting, sectors.EndedAt, sectors.DonePits, sectors.Pits) = (true, at, sectors.Pits, 0);
    }

    /// <summary>As soon as the lap is in the book its time is known: do the sectors fit? What the game does not count was no lap, for example the way out of the garage.</summary>
    private void Check(int car, CarSectors sectors, int classId)
    {
        if (Race.Laps[car].All is not [.., var lap] || Math.Abs(lap.EndedAt - sectors.EndedAt) > Tolerance)
        {
            sectors.Waiting = Frame.SessionTime - sectors.EndedAt < LongestWait;
            return;
        }
        (sectors.Waiting, sectors.Laps) = (false, Race.Laps[car].All.Length);
        (sectors.Last, sectors.Done) = (sectors.Done, sectors.Last);
        if (float.IsNaN(sectors.Last[Count - 1])) sectors.Last[Count - 1] = lap.Time - SumOf(sectors.Last.AsSpan(0, Count - 1));
        if (!(Math.Abs(SumOf(sectors.Last) - lap.Time) <= Tolerance) || sectors.Last.AsSpan(0, Count).ContainsAnyInRange(float.NegativeInfinity, 0))
        {
            Array.Fill(sectors.Last, float.NaN);
            return;
        }
        if (lap.Number >= 0)
        {
            var row = lap.Number % LapsKept;
            sectors.Last.CopyTo(sectors.Kept, row * MaxSectors);
            sectors.KeptLaps[row] = lap.Number;
        }
        if ((lap.Marks & LapMarks.Invalid) != 0) return;
        for (var i = 0; i < Count; i++)
            // Through the pits a piece of the track can be shorter.
            if ((sectors.DonePits & (1 << i)) == 0) Improve(sectors, classId, i, sectors.Last[i]);
        if (_lapsChosen < LapsToChoose && (Race.Me < 0 || Race.SameClass(car, Race.Me)) && _classes.TryGetValue(classId, out var best) && SumOf(best) > 0)
        {
            _lapsChosen++;
            Choose(best);
        }
        // The book of laps knows which ones may be the best: not the first one of a race in iRacing.
        if (!(lap.Time < sectors.BestLap && lap.Time <= Race.Laps[car].Best)) return;
        sectors.BestLap = lap.Time;
        sectors.Last.CopyTo(sectors.OnBest, 0);
    }

    private void Improve(CarSectors sectors, int classId, int sector, float time)
    {
        sectors.Best[sector] = float.MinNumber(sectors.Best[sector], time);
        foreach (var group in (ReadOnlySpan<int>)[classId, -1])
        {
            if (!_classes.TryGetValue(group, out var best))
            {
                _classes[group] = best = new float[MaxSectors];
                Array.Fill(best, float.NaN);
            }
            best[sector] = float.MinNumber(best[sector], time);
        }
    }

    // ---- which three are worth showing ----

    /// <summary>Before anybody has finished a lap the length has to do.</summary>
    private void ChooseByLength(IReadOnlyList<float> starts)
    {
        Span<float> lengths = stackalloc float[MaxSectors];
        for (var i = 0; i < Count; i++) lengths[i] = i >= starts.Count ? 1 : (i + 1 < starts.Count ? starts[i + 1] : 1) - starts[i];
        Choose(lengths);
    }

    private void Choose(ReadOnlySpan<float> sizes)
    {
        _shownCount = Math.Min(Count, MostShown);
        var chosen = 0;
        for (var n = 0; n < _shownCount; n++)
        {
            var longest = -1;
            for (var i = 0; i < Count; i++)
                if ((chosen & (1 << i)) == 0 && (longest < 0 || sizes[i] > sizes[longest])) longest = i;
            chosen |= 1 << longest;
        }
        for (int i = 0, n = 0; i < Count; i++)
            if ((chosen & (1 << i)) != 0) _shown[n++] = i;
    }

    // ---- small things ----

    private float At(float[]? times, int sector) => times is null || (uint)sector >= (uint)Count ? float.NaN : times[sector];

    /// <summary>NaN when one of them is missing.</summary>
    private float SumOf(ReadOnlySpan<float> times)
    {
        var sum = 0f;
        foreach (var time in times[..Math.Min(times.Length, Count)]) sum += time;
        return sum;
    }

    private sealed class CarSectors
    {
        /// <summary>The running lap, the finished one that waits for its time, and the latest one whose time is known.</summary>
        public float[] Running = new float[MaxSectors], Done = new float[MaxSectors], Last = new float[MaxSectors];
        public readonly float[] OnBest = new float[MaxSectors], Best = new float[MaxSectors];
        public float BestLap;
        /// <summary>The sectors of its newest laps, one row for each, and which lap that is.</summary>
        public readonly float[] Kept = new float[LapsKept * MaxSectors];
        public readonly int[] KeptLaps = new int[LapsKept];
        /// <summary>The running sector and when it began. / When the car was measured last.</summary>
        public int Sector;
        public double Since, SeenAt;
        /// <summary>One bit for every sector of the running and the finished lap in which the car was in the pit lane.</summary>
        public int Pits, DonePits;
        /// <summary>The finished lap waits for its time; it ended at.</summary>
        public bool Waiting;
        public double EndedAt;
        /// <summary>Laps in the book when <see cref="Last"/> came in.</summary>
        public int Laps;

        public CarSectors() => Clear();

        public void Clear()
        {
            foreach (var times in (ReadOnlySpan<float[]>)[Running, Done, Last, OnBest, Best]) Array.Fill(times, float.NaN);
            BestLap = float.PositiveInfinity;
            Array.Fill(KeptLaps, -1);
            (Sector, Since, SeenAt, Pits, DonePits, Waiting, EndedAt, Laps) = (-1, double.NaN, double.NaN, 0, 0, false, double.NaN, 0);
        }
    }
}
