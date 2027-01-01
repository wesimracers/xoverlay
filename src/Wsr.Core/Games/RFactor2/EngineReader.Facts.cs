using System.Text;
using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

public abstract partial class EngineReader
{
    private const int MostClasses = 63;
    private readonly DriverEntry?[] _drivers = new DriverEntry?[Frame.MaxCars];
    /// <summary>By class id, 0 = unknown. New ones come at the end, so an id keeps its meaning.</summary>
    private readonly List<ClassFacts> _classes = [new([], "")];
    private bool _factsOld;
    private long _version;
    private double _sessionLength = double.NaN;
    private (float Limiter, float Tank, byte Gears) _ownFacts;

    private sealed class ClassFacts(byte[] text, string name)
    {
        public readonly byte[] Text = text;
        public readonly string Name = name;
        public readonly (float Length, float Width) Size = Neighbours.SizeOf(name);
        /// <summary>Higher is faster, 0 = unknown.</summary>
        public int Speed;
    }

    /// <summary>Something others rely on is new: the facts are written again with the next timing table.</summary>
    private protected void FactsChanged() => _factsOld = true;

    /// <summary>How fast a class is by its name, 0 = unknown. Null when names mean nothing in this game: then the best laps tell.</summary>
    private protected abstract int? SpeedOf(string className);

    /// <summary>The car as the game calls it, the same for every livery.</summary>
    private protected abstract string CarNameOf(Grid.Entry entry);

    private protected abstract string GameBuild { get; }

    /// <summary>Adds what only this game knows.</summary>
    private protected abstract RaceInfo Complete(RaceInfo info, ReadOnlySpan<byte> session);

    private int ClassIdOf(ReadOnlySpan<byte> text)
    {
        for (var id = 1; id < _classes.Count; id++)
            if (text.SequenceEqual(_classes[id].Text)) return id;
        if (text.IsEmpty || _classes.Count > MostClasses) return 0;
        var name = Raw.Decode(text);
        _classes.Add(new ClassFacts(text.ToArray(), name) { Speed = SpeedOf(name) ?? 0 });
        return _classes.Count - 1;
    }

    /// <summary>The ids of the classes are our own: they get the meaning they had before this app was restarted.</summary>
    private void ArrangeClasses(RaceInfo earlier)
    {
        var now = _classes[1..];
        _classes.RemoveRange(1, now.Count);
        foreach (var (id, name) in earlier.Drivers.OfType<DriverEntry>().Where(driver => driver.ClassId > 0).Select(driver => (driver.ClassId, driver.ClassName)).Distinct().OrderBy(known => known.ClassId))
        {
            while (_classes.Count < id) _classes.Add(new ClassFacts([], ""));
            _classes.Add(now.Find(known => known.Name == name) ?? new ClassFacts(Encoding.UTF8.GetBytes(name), name) { Speed = SpeedOf(name) ?? 0 });
        }
        _classes.AddRange(now.Where(known => !_classes.Contains(known)));
    }

    /// <summary>The fastest class is the one with the best lap. Unknown for all of them until every class here has one.</summary>
    private void RankClasses()
    {
        Span<float> best = stackalloc float[MostClasses + 1];
        best.Fill(float.NaN);
        for (var car = 0; car < _grid.Count; car++)
        {
            if (!_grid.IsHere(car)) continue;
            ref var fastest = ref best[_grid[car].ClassId];
            if (float.IsNaN(fastest)) fastest = float.PositiveInfinity;
            if (_cars[car].BestLap < fastest) fastest = _cars[car].BestLap;
        }
        var complete = !best.Contains(float.PositiveInfinity);
        for (var id = 1; id < _classes.Count; id++)
        {
            var speed = 0;
            foreach (var other in best)
                if (complete && other >= best[id]) speed++;
            if (speed == _classes[id].Speed) continue;
            _classes[id].Speed = speed;
            for (var car = 0; car < _grid.Count; car++) _grid[car].Changed |= _grid[car].ClassId == id;
            _factsOld = true;
        }
    }

    /// <summary>What can change without any name being new.</summary>
    private void CheckFacts()
    {
        if (SpeedOf("") is null) RankClasses();
        if (LengthOfSession() is var length && (double.IsNaN(length) != double.IsNaN(_sessionLength) || Math.Abs(length - _sessionLength) > 1)) (_sessionLength, _factsOld) = (length, true);
        if (!_hasMine) return;
        var own = (Raw.Positive(_mine, CarAt.Limiter), Raw.Positive(_mine, CarAt.Tank), _mine[CarAt.Gears]);
        if (!own.Equals(_ownFacts)) (_ownFacts, _factsOld) = (own, true);
    }

    /// <summary>A few new objects whenever somebody comes, goes or swaps; nothing on all other readings.</summary>
    private void WriteFacts()
    {
        _factsOld = false;
        for (var car = 0; car < _grid.Count; car++)
        {
            if (_grid[car].Changed) _drivers[car] = Describe(car, _grid[car]);
            _grid[car].Changed = false;
        }
        var track = _track.ToString();
        var kind = _sessionNumber switch { 0 => SessionKind.Testing, < 5 => SessionKind.Practice, < 9 => SessionKind.Qualifying, 9 => SessionKind.WarmUp, _ => SessionKind.Race };
        Info = Complete(new RaceInfo
        {
            Sim = Sim, Version = ++_version, SessionId = _sessionId, GameBuild = GameBuild,
            Track = new TrackInfo
            {
                Key = KeyOf(Sim, track), Name = track, LengthMetres = (float)_length, PitSpeedLimit = _pitLimit > 0 ? _pitLimit / 3.6f : float.NaN,
                PitStallFraction = _pitBox != 0 && _pitBox / _length is var box ? (float)(box - Math.Floor(box)) : float.NaN,
            },
            // Sessions = [new SessionItem(0, kind, kind.Name(), _sessionLength, _lapLimit)],  // 270101-164026 CLA
            Sessions = [new SessionItem(0, kind, kind.Name(), _sessionLength, _lapLimit) { Alone = IsAlone }],  // 270101-164026 CLA
            Drivers = _drivers.AsSpan(0, _grid.Count).ToArray(),
            QualifyingClassPosition = GridByClass(),
            PlayerCar = _me < 0 ? PlayerCarInfo.Unknown : new PlayerCarInfo
            {
                Path = CarNameOf(_grid[_me]), Name = CarNameOf(_grid[_me]), RedlineRpm = _ownFacts.Limiter, TankLitres = _ownFacts.Tank, ForwardGears = _ownFacts.Gears,
                Wheelbase = library?.Find(CarNameOf(_grid[_me]))?.Wheelbase ?? float.NaN,
            },
        }, _session);
    }

    private DriverEntry Describe(int car, Grid.Entry entry)
    {
        var (team, number) = TakeApart(entry.Vehicle.ToString());
        var type = _classes[entry.ClassId];
        return new DriverEntry
        {
            CarIndex = car, EntryId = entry.Id, Name = entry.Driver.ToString(), TeamName = team, CarNumber = number, CarPath = CarNameOf(entry), CarName = CarNameOf(entry),
            ClassId = entry.ClassId, ClassName = type.Name, ClassSpeed = type.Speed, IsAi = entry.IsAi, IsPaceCar = entry.IsPaceCar,
        };
    }

    /// <summary>LMU calls an entry "Kessel Racing 2026 #74:ELMS": team, season, number, livery.</summary>
    internal static (string Team, string Number) TakeApart(string vehicle)
    {
        var sign = vehicle.LastIndexOf('#');
        var end = sign + 1;
        while (sign >= 0 && end < vehicle.Length && char.IsAsciiLetterOrDigit(vehicle[end])) end++;
        if (sign < 0 || end == sign + 1) return (vehicle, "");
        var team = vehicle.AsSpan(0, sign).TrimEnd();
        if (team is [.., ' ', '2', '0', >= '0' and <= '9', >= '0' and <= '9']) team = team[..^5].TrimEnd();
        return (team.ToString(), vehicle[(sign + 1)..end]);
    }

    /// <summary>Seconds from the green flag to the end of a race, or of the whole session.</summary>
    private double LengthOfSession() => _race ? WholeMinutes(_end - _greenAt) : Math.Round(_end);

    private Dictionary<int, int> GridByClass()
    {
        var places = new Dictionary<int, int>();
        for (var car = 0; car < _grid.Count; car++)
        {
            if (_grid[car] is not { GridPlace: > 0 } mine) continue;
            var place = 1;
            for (var other = 0; other < _grid.Count; other++)
                if (_grid[other].ClassId == mine.ClassId && _grid[other].GridPlace > 0 && _grid[other].GridPlace < mine.GridPlace) place++;
            places[car] = place;
        }
        return places;
    }

    /// <summary>The key under which everything about a track is kept.</summary>
    internal static string KeyOf(Sim sim, string track) => $"{(sim == Sim.LeMansUltimate ? "lmu" : "rf2")}-{Slug(track)}";

    /// <summary>Small letters, digits and single dashes, fit for a file name.</summary>
    internal static string Slug(string name)
    {
        var slug = new StringBuilder(name.Length);
        foreach (var letter in name)
            if (char.IsAsciiLetterOrDigit(letter)) slug.Append(char.ToLowerInvariant(letter));
            else if (letter < 128 && slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        return slug.ToString().TrimEnd('-');
    }
}
