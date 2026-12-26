using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Proof;

/// <summary>
/// An invented session on a thread of its own, as the race has one in the app. It runs ahead to a moment as fast as it can, while nobody watches, and goes on
/// from there in real time.
/// </summary>
internal sealed class PlayedRace : IRaceAccess, IDisposable
{
    // In seconds.
    private const double Step = 0.05, LongestStep = 0.25;
    /// <summary>For laps long ago large steps are good enough. What his feet do in a corner can only be told from smaller ones.</summary>
    private const double Coarse = 0.5, Fine = 0.1, LongAgo = 1200;
    /// <summary>In one corner the target lap is so much faster than he is, so there is something to find.</summary>
    private const float Better = 0.1f, AroundIt = 0.03f;
    /// <summary>What is on his car, in the words of iRacing.</summary>
    internal const string Setup = "TiresAero/TireType/TireType=Dry|TiresAero/AeroBalanceCalc/FrontDownforce=38.92%|Chassis/FrontBrakes/ArbBlades=4|Chassis/FrontBrakes/TotalToeIn=-1.2 mm|Chassis/FrontBrakes/BrakePads=Medium"
        + "|Chassis/LeftFront/RideHeight=50.0 mm|Chassis/LeftFront/BumpRubberGap=15 mm|Chassis/LeftFront/SpringRate=230 N/mm|Chassis/LeftFront/Camber=-3.5 deg|Chassis/RightFront/RideHeight=50.0 mm|Chassis/RightFront/BumpRubberGap=15 mm|Chassis/RightFront/SpringRate=230 N/mm|Chassis/RightFront/Camber=-3.5 deg"
        + "|Chassis/LeftRear/RideHeight=66.0 mm|Chassis/LeftRear/BumpRubberGap=20 mm|Chassis/LeftRear/SpringRate=200 N/mm|Chassis/LeftRear/Camber=-2.8 deg|Chassis/RightRear/RideHeight=66.0 mm|Chassis/RightRear/BumpRubberGap=20 mm|Chassis/RightRear/SpringRate=200 N/mm|Chassis/RightRear/Camber=-2.8 deg"
        + "|Chassis/Rear/FuelLevel=50.0 L|Chassis/Rear/ArbBlades=3|Chassis/Rear/RearWingAngle=7 degrees|Chassis/InCarAdjustments/BrakePressureBias=52.50%|Chassis/InCarAdjustments/AbsSetting=5 (ABS)|Chassis/InCarAdjustments/TcSetting=4 (TC)"
        + "|Chassis/GearsDifferential/FrictionFaces=8|Chassis/GearsDifferential/DiffPreload=100 Nm|Dampers/FrontDampers/LowSpeedCompressionDamping=6 clicks|Dampers/RearDampers/LowSpeedReboundDamping=7 clicks";
    private readonly RaceSimulator _truth;
    private readonly RaceInfo _info;
    private readonly RaceState _race = new(NoKnowledge.Instance);
    private readonly Action<RaceState> _always;
    private readonly Frame _frame = new();
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile Action<RaceState>? _follower;
    private volatile bool _stop;
    private bool _isOut;
    private double _clock;

    /// <param name="always">Sees every picture of it, also those on the way to a moment.</param>
    /// <param name="real">Null = the invented car.</param>
    public PlayedRace(DemoScript script, bool isPractice, Action<RaceState> always, TalkCar? real = null)
    {
        (_truth, _always) = (new RaceSimulator(script), always);
        var car = real is null ? _truth.Info.PlayerCar : _truth.Info.PlayerCar with { Path = real.Path, Name = real.Name };
        _info = _truth.Info with
        {
            Sessions = isPractice ? [new SessionItem(0, SessionKind.Practice, "Practice", script.RaceSeconds, -1)] : _truth.Info.Sessions,
            PlayerCar = car with { SetupName = "my_race.sto" }, Setup = real?.Setup is "" ? null : new SetupSheet(car.Path, "my_race", 1, (real?.Setup ?? Setup).Split('|').Select(line => line.Split('=')).ToDictionary(line => line[0], line => line[1])),
        };
        _thread = new Thread(Run) { Name = "played race", IsBackground = true };
        _thread.Start();
    }

    public double Clock => Volatile.Read(ref _clock);

    public void Follow(Action<RaceState>? everyFrame) => _follower = everyFrame;

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _posts.Enqueue(() =>
        {
            if (stop.IsCancellationRequested) return;
            try
            {
                answer.SetResult(question(_race));
            }
            catch (Exception error)
            {
                answer.SetException(error);
            }
        });
        _wake.Set();
        return answer.Task.WaitAsync(stop);
    }

    /// <param name="at">Seconds of the session.</param>
    /// <param name="isOut">From then on he is not in his car.</param>
    public Task GoToAsync(double at, bool isOut, CancellationToken stop) => AskAsync(_ =>
    {
        _isOut = false;
        // A new session begins without a target, so it can only be chosen when the first picture is there.
        _truth.RunUntil(Math.Min(at, _truth.Time + 1), Coarse, _frame, Show);
        if (_race.Target.Lap is null) _race.Target.Choose(TargetFor(_truth.Track, _truth.ClassOf(_truth.Player)));
        _truth.RunUntil(at - LongAgo, Coarse, _frame, Show);
        _truth.RunUntil(at, Fine, _frame, Show);
        _isOut = isOut;
        return true;
    }, stop);

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join();
        _wake.Dispose();
    }

    private void Run()
    {
        var last = Stopwatch.GetTimestamp();
        while (!_stop)
        {
            _wake.WaitOne(TimeSpan.FromSeconds(Step));
            while (_posts.TryDequeue(out var work)) work();
            // Before the first moment there is no race.
            if (Stopwatch.GetElapsedTime(last).TotalSeconds is var passed && (passed < Step || _clock == 0)) continue;
            last = Stopwatch.GetTimestamp();
            _truth.Step(Math.Min(passed, LongestStep), _frame);
            Show(_frame);
            _follower?.Invoke(_race);
        }
    }

    private void Show(Frame frame)
    {
        if (_isOut) frame.Player.Driving = false;
        _race.Update(frame, _info);
        _always(_race);
        Volatile.Write(ref _clock, frame.Clock);
    }

    /// <summary>The best lap of his car, by somebody who carries more speed through turn six, a hairpin in the second sector.</summary>
    private static TargetLap TargetFor(DemoTrack track, DemoClass car)
    {
        var lap = track.LapOf(car);
        var corner = track.Bends[5];
        var middle = corner.Start + (corner.Length / track.Length / 2);
        var (seconds, speed) = (new float[lap.Steps + 1], lap.Speed.ToArray());
        for (var step = 0; step <= lap.Steps; step++)
        {
            var away = MathF.Abs((step / (float)lap.Steps) - middle) / AroundIt;
            if (away < 1) speed[step] *= 1 + (Better * MathF.Pow(MathF.Cos(away * MathF.PI / 2), 2));
            if (step > 0) seconds[step] = seconds[step - 1] + (lap.Length / lap.Steps * 2 / (speed[step] + speed[step - 1]));
        }
        // return new TargetLap(lap.Length, seconds, lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = speed, Turns = lap.Turns, Source = TargetSource.LapFile };  // 261226-134130 CLA
        return new TargetLap(lap.Length, seconds, lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = speed, Yaw = lap.Yaw, Wheel = lap.Wheel, Source = TargetSource.LapFile };  // 261226-134130 CLA
    }
}
