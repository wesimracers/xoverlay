using System.Buffers.Binary;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>A car the way the engine writes it: its own units, signs and gaps, not ours.</summary>
internal sealed class FakeCar
{
    public int Slot, Grid = -1;
    public string Driver = "", Vehicle = "Team 2026 #1:LM", Class = "GT3", Model = "Ferrari 296 LMGT3 Evo", FrontTyre = "Medium", RearTyre = "Medium";
    public short Laps, Stops, Penalties;
    /// <summary>1, 2, and 0 for the third.</summary>
    public sbyte Sector = 1, Finish, Control = 2;
    public double Distance, BestLap = -1, LastLap = -1, LastSector1, LastSector2, Sector1 = -1, Sector2 = -1, BehindLeader, LapStart = -1;
    public float BestLapSector1 = -1, BestLapSector2 = -1, PitBox = 100;
    public bool IsPlayer, InPits, InGarage;
    public byte Place = 1, PitState, Phase = 5, Flag, FuelShare;
    public double X, Z, Speed, SideSpeed, Heading, YawRate, PushLeft, PushForward;

    /// <summary>False: the car stands only in the timing table.</summary>
    public bool HasInstruments = true;
    /// <summary>Seconds its instruments are behind the clock of the session.</summary>
    public double Late;
    public int Gear = 4;
    // public double Rpm = 6500, Water = 80, Oil = 95, Throttle, Brake, Steering, Clutch, Fuel, Tank = 120, Limiter = 8000, RearBias = 0.48, Battery, ImpactAt, Impact;  // 270101-164026 CLA
    public double Rpm = 6500, Water = 80, Oil = 95, Throttle, Brake, Steering, Clutch, Fuel, Tank = 120, Limiter = 8000, RearBias = 0.48, Battery, ImpactAt, Impact, ImpactLeft, ImpactBack;  // 270101-164026 CLA
    public float WheelRange, SeenWheelRange = 540, Energy;
    public byte ClassCode = 6, Steps;
    public bool InLane, LimiterOn, LapInvalid, Abs, TractionControl, Overheating, PartLost;
    public byte[] Dents = new byte[8];
    /// <summary>TC, TC slip, TC cut, ABS, motor map, migration, front bar, rear bar: position and highest one.</summary>
    public byte[] Dials = new byte[16];
    public double DeltaBest;
    /// <summary>Left front, right front, left rear, right rear. Temperatures in Kelvin.</summary>
    public byte[] Compounds = [1, 1, 1, 1], Surfaces = new byte[4];
    public string[] Terrain = ["ROAD", "ROAD", "ROAD", "ROAD"];
    public double[] Inner = [350, 350, 350, 350], Skin = [330, 330, 330, 330], Pressure = [170, 170, 170, 170], Tread = [0.95, 0.95, 0.95, 0.95], BrakeTemp = [600, 600, 600, 600], BrakePressure = new double[4], Height = [0.05, 0.05, 0.06, 0.06];
    public bool[] Flat = new bool[4];
}

/// <summary>
/// Le Mans Ultimate or rFactor 2 without the game: the blocks of memory they would show. The places of the numbers are written
/// down here a second time on purpose, as the real game has them, so that a slip in the reader cannot hide.
/// </summary>
internal sealed class FakeGame
{
    private readonly bool _lmu;
    private readonly Block _main, _gate, _timing, _instruments, _rules;
    private readonly int _session, _rows, _cars;
    private readonly Random _random = new(5);

    public FakeGame(Sim sim, IKnowledge? knowledge = null)
    {
        _lmu = sim == Sim.LeMansUltimate;
        (_main, _gate) = (new Block(327_680), new Block(4096));
        (_timing, _instruments, _rules) = _lmu ? (_main, _main, new Block(0)) : (new Block(77_824), new Block(245_760), new Block(49_152));
        (_session, _rows, _cars) = _lmu ? (1632, 2192, 128_468) : (12, 560, 16);
        Page = new LmuPage(Web, () => Now) { Patience = TimeSpan.FromSeconds(0.55) };
        Reader = NewReader(knowledge);
    }

    /// <summary>Another one that looks at the same memory, as after a restart of the app.</summary>
    public EngineReader NewReader(IKnowledge? knowledge = null) =>
        _lmu ? new LmuReader(_main, _gate, RunAtOnce.Instance, () => Now, Page, knowledge is null ? null : new CarNames(knowledge)) : new RFactor2Reader(_instruments, _timing, _rules, () => Now);

    public EngineReader Reader { get; }
    public Wsr.Tests.FakeWeb Web { get; } = new();
    public LmuPage Page { get; }
    /// <summary>Our own steady clock.</summary>
    public double Now = 1000;
    public Frame Frame { get; } = new();

    public string Track = "Circuit de la Sarthe", Server = "", UserData = "";
    public int Session = 10, LapLimit = int.MaxValue, Version = 15_020;
    public double Clock = 100, End = 3700, Length = 5000, Air = 20, Road = 30, Rain, Wetness;
    public float TimeOfDay = 50_000, StartTime = 49_900;
    /// <summary>Null = what is left until <see cref="End"/>.</summary>
    public float? TimeLeft;
    public byte Phase = 5, Rubber = 2, StepsPerPenalty = 12, StepsPerPoint = 4;
    public sbyte Yellow;
    public byte[] Flags = [11, 11, 11];
    public byte Network;
    public bool Driving = true, FixedSetup, SafetyCar;
    public string Text = "";
    public List<FakeCar> Cars { get; } = [];

    /// <summary>The blocks, by the names under which Windows shows them.</summary>
    public IReadOnlyList<(string Name, byte[] Data)> Blocks => _lmu
        ? [(LmuReader.MemoryName, _main.Data), (LmuReader.GateName, _gate.Data)]
        : [(RFactor2Reader.InstrumentMemory, _instruments.Data), (RFactor2Reader.TimingMemory, _timing.Data), (RFactor2Reader.RulesMemory, _rules.Data)];

    public bool Running { set => _main.Exists = _gate.Exists = _timing.Exists = _instruments.Exists = _rules.Exists = value; }
    /// <summary>Somebody holds LMU's lock.</summary>
    public bool Locked { set => Int(_gate.Data, 4, value ? 1 : 0); }
    /// <summary>Called every time the reader looks at the lock.</summary>
    public Action? LockLooked { set => _gate.Looked = value; }
    /// <summary>What the memory holds is torn: the game is in the middle of writing.</summary>
    public bool Writing { set => Int(_timing.Data, 0, _count + (value ? 1 : 0)); }

    /// <summary>One update of both tables, read at once.</summary>
    public ReadResult Step(double seconds = 0.2, bool timing = true)
    {
        Clock += seconds;
        Now += seconds;
        if (timing) WriteTiming();
        WriteInstruments();
        return Reader.Read(Frame);
    }

    public int IndexOf(string driver) => Array.FindIndex([.. Reader.Info.Drivers], entry => entry?.Name == driver);

    public ref CarSample Car(string driver) => ref Frame.Cars[IndexOf(driver)];

    private int _count = 1;

    /// <summary>Overwrites some places of the tables with something that makes no sense.</summary>
    public void Spoil(Random random)
    {
        ReadOnlySpan<double> odd = [0, -1, double.NaN, double.PositiveInfinity, 1e300, -1e300, 1e9, -1e9, 0.5];
        for (var i = random.Next(4); i > 0; i--)
        {
            var (block, at) = random.Next(3) switch
            {
                0 => (_timing, _session + 64 + random.Next(476)), 1 => (_timing, _rows + random.Next((Cars.Count * 584) - 8)), _ => (_instruments, _cars + random.Next((Cars.Count * 1888) - 8)),
            };
            if (random.Next(2) == 0) Double(block.Data, at, odd[random.Next(odd.Length)]);
            else block.Data[at] = (byte)random.Next(256);
        }
    }

    public void WriteTiming()
    {
        var data = _timing.Data.AsSpan();
        if (_lmu)
        {
            Int(data, 64, Version);
            Letters(data, 332, 260, UserData);
            var text = Encoding.UTF8.GetBytes(Text);
            BinaryPrimitives.WriteInt64LittleEndian(data[2184..], text.Length);
            text.CopyTo(data[62_928..]);
        }
        else
        {
            Int(data, 0, ++_count);
        }
        var session = data.Slice(_session, 548);
        // Behind the end of a text the game leaves changing rubbish.
        _random.NextBytes(session[..64]);
        Letters(session, 0, 64, Track, clear: false);
        Int(session, 64, Session);
        Double(session, 68, Clock);
        Double(session, 76, End);
        Int(session, 84, LapLimit);
        Double(session, 88, Length);
        Int(session, 104, Cars.Count);
        (session[108], session[109], session[115]) = (Phase, (byte)Yellow, Driving ? (byte)1 : (byte)0);
        Flags.CopyTo(session[110..]);
        Double(session, 220, Rain);
        Double(session, 228, Air);
        Double(session, 236, Road);
        session[284] = Network;
        Letters(session, 296, 32, Server);
        Single(session, 328, StartTime);
        Double(session, 332, Wetness);
        if (_lmu)
        {
            Single(session, 340, TimeLeft ?? (float)Math.Max(0, End - Clock));
            Single(session, 344, TimeOfDay);
            (session[348], session[349], session[351], session[352]) = (FixedSetup ? (byte)1 : (byte)0, Rubber, StepsPerPenalty, StepsPerPoint);
        }
        for (var i = 0; i < Cars.Count; i++) WriteRow(data.Slice(_rows + (i * 584), 584), Cars[i]);
        if (_lmu) return;
        Int(data, 4, _count);
        _rules.Data[47] = _rules.Data[46] = SafetyCar ? (byte)1 : (byte)0;
    }

    private static void WriteRow(Span<byte> row, FakeCar car)
    {
        Int(row, 0, car.Slot);
        Letters(row, 4, 32, car.Driver);
        Letters(row, 36, 64, car.Vehicle);
        Short(row, 100, car.Laps);
        (row[102], row[103]) = ((byte)car.Sector, (byte)car.Finish);
        Double(row, 104, car.Distance);
        Double(row, 144, car.BestLap);
        Double(row, 152, car.LastSector1);
        Double(row, 160, car.LastSector2);
        Double(row, 168, car.LastLap);
        Double(row, 176, car.Sector1);
        Double(row, 184, car.Sector2);
        Short(row, 192, car.Stops);
        Short(row, 194, car.Penalties);
        (row[196], row[197], row[198], row[199]) = (Bit(car.IsPlayer), (byte)car.Control, Bit(car.InPits), car.Place);
        Letters(row, 200, 32, car.Class);
        Double(row, 244, car.BehindLeader);
        Double(row, 256, car.LapStart);
        Double(row, 264, car.X);
        Double(row, 280, car.Z);
        Double(row, 288, car.SideSpeed);
        Double(row, 304, -car.Speed);
        (row[457], row[459], row[504], row[507], row[578]) = (car.PitState, car.Phase, car.Flag, Bit(car.InGarage), car.FuelShare);
        Int(row, 460, car.Grid);
        Single(row, 524, car.PitBox);
        Single(row, 528, car.BestLapSector1);
        Single(row, 532, car.BestLapSector2);
    }

    /// <summary>In another order than the timing table, as the real games do.</summary>
    public void WriteInstruments()
    {
        var data = _instruments.Data.AsSpan();
        var cars = Cars.Where(car => car.HasInstruments).Reverse().ToArray();
        if (_lmu) data[128_464] = (byte)cars.Length;
        else (_instruments.Data[12], _instruments.Data[13]) = ((byte)cars.Length, 0);
        for (var i = 0; i < cars.Length; i++) WriteCar(data.Slice(_cars + (i * 1888), 1888), cars[i]);
    }

    private void WriteCar(Span<byte> row, FakeCar car)
    {
        Int(row, 0, car.Slot);
        Double(row, 12, Clock - car.Late);
        Double(row, 24, car.LapStart);
        var clock = car.Late;
        // The car's own axes point left, up and back; x is east and z is north.
        var (sin, cos) = (Math.Sin(car.Heading), Math.Cos(car.Heading));
        Double(row, 160, car.X - (car.Speed * sin * clock));
        Double(row, 176, car.Z - (car.Speed * cos * clock));
        Double(row, 184, car.SideSpeed);
        Double(row, 200, -car.Speed);
        Double(row, 208, car.PushLeft);
        Double(row, 224, -car.PushForward);
        Double(row, 232, -cos);
        Double(row, 248, -sin);
        Double(row, 264, 1);
        Double(row, 280, sin);
        Double(row, 296, -cos);
        Double(row, 312, -car.YawRate);
        Int(row, 352, car.Gear);
        ReadOnlySpan<(int At, double Value)> numbers =
        [
            // (356, car.Rpm), (364, car.Water), (372, car.Oil), (388, car.Throttle), (396, car.Brake), (404, car.Steering), (412, car.Clutch), (524, car.Fuel), (532, car.Limiter), (552, car.ImpactAt), (560, car.Impact),  // 270101-164026 CLA
            (356, car.Rpm), (364, car.Water), (372, car.Oil), (388, car.Throttle), (396, car.Brake), (404, car.Steering), (412, car.Clutch), (524, car.Fuel), (532, car.Limiter), (552, car.ImpactAt), (560, car.Impact), (568, car.ImpactLeft), (584, car.ImpactBack),  // 270101-164026 CLA
            (608, car.Tank), (664, car.RearBias), (704, car.Battery),
        ];
        foreach (var (at, value) in numbers) Double(row, at, value);
        (row[541], row[542], row[604], row[605]) = (Bit(car.Overheating), Bit(car.PartLost), Bit(car.LimiterOn), 6);
        car.Dents.CopyTo(row[544..]);
        Int(row, 600, Math.Max(0, (car.Sector + 2) % 3) | (car.InLane ? int.MinValue : 0));
        Letters(row, 620, 18, car.FrontTyre);
        Letters(row, 638, 18, car.RearTyre);
        Single(row, 660, car.SeenWheelRange);
        Single(row, 692, car.WheelRange);
        for (var i = 0; i < 4; i++) WriteWheel(row.Slice(848 + (i * 260), 260), car, i);
        if (!_lmu) return;
        Double(row, 696, car.DeltaBest);
        // 748 says that the limiter holds the car back at this moment, which is not whether it is on.
        (row[745], row[746], row[747], row[748]) = (Bit(car.LapInvalid), Bit(car.Abs), Bit(car.TractionControl), 0);
        car.Dials.CopyTo(row[750..]);
        row[767] = car.Steps;
        Single(row, 776, car.Energy);
        Letters(row, 796, 30, car.Model);
        row[826] = car.ClassCode;
    }

    private void WriteWheel(Span<byte> wheel, FakeCar car, int i)
    {
        Double(wheel, 8, car.Height[i]);
        Double(wheel, 24, car.BrakeTemp[i]);
        Double(wheel, 32, car.BrakePressure[i]);
        Double(wheel, 40, -car.Speed / 0.345);
        Double(wheel, 120, car.Pressure[i]);
        for (var zone = 0; zone < 3; zone++)
        {
            Double(wheel, 128 + (zone * 8), car.Skin[i] + zone);
            Double(wheel, 212 + (zone * 8), car.Inner[i] == 0 ? 0 : car.Inner[i] + zone);
        }
        Double(wheel, 152, car.Tread[i]);
        Letters(wheel, 160, 16, car.Terrain[i]);
        (wheel[176], wheel[177], wheel[179]) = (car.Surfaces[i], Bit(car.Flat[i]), 34);
        if (!_lmu) return;
        Single(wheel, 236, 92);
        (wheel[240], wheel[241]) = (car.Compounds[i], car.Compounds[i]);
    }

    /// <summary>A simulated race goes on and the game shows it. Nobody has read it yet.</summary>
    /// <param name="timing">The table with all cars is new too. It comes only five times per second.</param>
    public void Follow(RaceSimulator race, double seconds, Frame truth, bool timing)
    {
        race.Step(seconds, truth);
        Show(race, truth);
        Now += seconds;
        if (timing) WriteTiming();
        WriteInstruments();
    }

    /// <summary>Writes a simulated race as the game would show it at this moment.</summary>
    /// <param name="truth">The frame the simulator has just written.</param>
    public void Show(RaceSimulator race, Frame truth)
    {
        const double green = 60;
        (Session, Clock, Length, LapLimit) = (10, truth.SessionTime, race.Info.Track.LengthMetres, int.MaxValue);
        End = race.Phase == SessionPhase.Formation ? int.MinValue : green + race.Info.Sessions[0].TimeLimit;
        Phase = race.Phase switch { SessionPhase.Formation => 3, SessionPhase.Racing => 5, _ => 8 };
        if (Cars.Count == 0)
            for (var i = 0; i < race.CarCount; i++) Cars.Add(new FakeCar { Slot = 90 + i, Driver = race.Info.Drivers[i]!.Name + i, Vehicle = $"Team {i} 2026 #{i}:LM", Class = race.ClassOf(i).Name switch { "GTP" => "Hyper", "LMP2" => "LMP2", _ => "GT3" }, Control = 1, Grid = i + 1 });
        foreach (var car in Cars)
        {
            var i = car.Slot - 90;
            if ((uint)i >= (uint)race.CarCount) continue;       // a guest the test looks after itself
            var seen = truth.Cars[i];
            var laps = Math.Max(0, Math.Floor(race.Distance(i)));
            (car.IsPlayer, car.Control) = (i == truth.PlayerIndex, i == truth.PlayerIndex ? (sbyte)0 : (sbyte)1);
            (car.Laps, car.Distance, car.Place) = ((short)laps, (race.Distance(i) - laps) * Length, (byte)seen.Position);
            // The first lap of everybody begins with the green flag, wherever he is then.
            car.LapStart = race.Phase == SessionPhase.Formation ? -1 : laps == 0 ? green : car.IsPlayer ? Clock - truth.Player.CurrentLapTime : car.LapStart;
            (car.X, car.Z, car.Speed, car.Stops, car.Finish) = (seen.X, seen.Z, seen.Speed, (short)seen.PitStops, seen.Outcome == CarOutcome.Finished ? (sbyte)1 : (sbyte)0);
            car.Sector = seen.Sector switch { 0 => 1, 1 => 2, _ => 0 };
            (car.Sector1, car.Sector2) = Added(seen.RunningSectors);
            (car.LastSector1, car.LastSector2) = Added(seen.LastSectors);
            (car.BestLapSector1, car.BestLapSector2) = ((float)Added(seen.BestLapSectors).One, (float)Added(seen.BestLapSectors).Both);
            (car.LastLap, car.BestLap) = (float.IsNaN(seen.LastLap) ? -1 : seen.LastLap, float.IsNaN(seen.BestLap) ? -1 : seen.BestLap);
            car.BehindLeader = float.IsNaN(seen.TimeBehindLeader) ? 0 : seen.TimeBehindLeader;
            car.InPits = car.InLane = seen.OnPitRoad;
            // rFactor 2: 3 = the crew works, 4 = it has finished and the car may go. LMU: 4 as long as the crew has the car, 3 never.
            var works = !car.IsPlayer || truth.Player.PitServiceActive;
            car.PitState = seen.Spot != TrackSpot.PitStall ? (byte)0 : _lmu ? works ? (byte)4 : (byte)0 : works ? (byte)3 : (byte)4;
            (car.Rpm, car.Gear, car.Tank, car.Fuel) = (seen.Rpm, seen.Gear, race.ClassOf(i).Tank, car.IsPlayer ? truth.Player.FuelLitres : race.Fuel(i));
            car.Energy = _lmu ? seen.EnergyFraction : 0;
            Array.Fill(car.Compounds, race.Tyre(i) == TyreKind.Wet ? (byte)3 : (byte)1);
            car.FrontTyre = car.RearTyre = race.Tyre(i) == TyreKind.Wet ? "Wet" : "Medium";
            if (car.IsPlayer) ShowDriving(car, truth.Player);
        }

        static (double One, double Both) Added(Splits splits) => (float.IsNaN(splits.One) ? -1 : splits.One, float.IsNaN(splits.Two) ? -1 : splits.One + splits.Two);
    }

    /// <summary>The instruments of the own car are of this very moment, also between two timing tables.</summary>
    private static void ShowDriving(FakeCar car, PlayerSample player)
    {
        car.Speed = Math.Sqrt(Math.Max(0, (player.Speed * player.Speed) - (player.SideSpeed * player.SideSpeed)));
        (car.Throttle, car.Brake, car.Clutch, car.Abs, car.TractionControl) = (player.Throttle, player.Brake, player.ClutchPedal, player.AbsActive, player.TractionControlActive);
        // The game counts to the right, as a share of the whole way.
        (car.WheelRange, car.Steering) = (2 * float.RadiansToDegrees(player.SteeringLock), -player.Steering / player.SteeringLock);
        (car.Heading, car.YawRate, car.SideSpeed, car.PushLeft, car.PushForward) = (player.Heading, player.YawRate, player.SideSpeed, player.LatAccel, player.LongAccel);
    }

    private static byte Bit(bool value) => value ? (byte)1 : (byte)0;

    private static void Int(Span<byte> data, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data[at..], value);

    private static void Short(Span<byte> data, int at, short value) => BinaryPrimitives.WriteInt16LittleEndian(data[at..], value);

    private static void Double(Span<byte> data, int at, double value) => BinaryPrimitives.WriteDoubleLittleEndian(data[at..], value);

    private static void Single(Span<byte> data, int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(data[at..], value);

    private static void Letters(Span<byte> data, int at, int most, string text, bool clear = true)
    {
        var place = data.Slice(at, most);
        if (clear) place.Clear();
        var bytes = Encoding.UTF8.GetBytes(text);
        bytes.AsSpan(0, Math.Min(bytes.Length, most)).CopyTo(place);
        if (bytes.Length < most) place[bytes.Length] = 0;
    }

    /// <summary>A block of memory with a name: it is there or not.</summary>
    internal sealed class Block(int size) : IGameMemory
    {
        public readonly byte[] Data = new byte[size];
        public bool Exists = size > 0;
        public Action? Looked;

        public bool IsOpen { get; private set; }

        public ReadOnlySpan<byte> Bytes
        {
            get
            {
                Looked?.Invoke();
                return IsOpen ? Data : default;
            }
        }

        public bool TryOpen() => IsOpen = Exists;

        public void Close() => IsOpen = false;

        public void Dispose() => Close();
    }
}
