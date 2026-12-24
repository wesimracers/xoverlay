namespace Wsr.Core.Setup;

/// <summary>What the laps say about one number.</summary>
/// <param name="Low">The true number is between Low and High in 9 of 10 cases.</param>
/// <param name="Odds">How many times better the laps fit "there is a difference" than "there is none". Looking again and again does not raise it by itself: without a real difference it reaches 20 in at most 1 of 20 tests, however often one looks.</param>
/// <param name="Noise">Spread from lap to lap that is left when everything known is taken out.</param>
internal readonly record struct Estimate(double Mean, double Low, double High, double ChancePositive, double Odds, double Noise)
{
    public const double Proof = 20;

    /// <summary>Half the width of Low to High in standard deviations.</summary>
    public const double NineInTen = 1.6449;
}

/// <summary>
/// Straight-line statistics with expectations: a measured number per lap is explained by several causes at once (setup,
/// fuel, tyre age, learning), each with an expected size and how sure that is. What a run has of its own, good or bad, is
/// a cause too: otherwise ten laps in a row would look like ten proofs. How much laps and runs scatter is not known either,
/// so the answer is averaged over many possible values. Cause 0 is the one that is asked for.
/// </summary>
internal sealed class LapModel
{
    /// <summary>A lap further away than this many times the usual spread was a mistake or luck: it counts less the further it is away.</summary>
    private const double Far = 2.5;
    /// <summary>A spread so wide that it expects nothing.</summary>
    private const double Open = 10;
    private static readonly double[] RunSteps = [0, 0.6, 1.2, 2.4], RunShares = [0.2, 0.3, 0.35, 0.15];
    /// <summary>Most differences are about as large as expected, some are three times as large.</summary>
    private static readonly double[] Sizes = [1, 3], SizeShares = [0.7, 0.3];
    private readonly double[] _expected, _spread;
    private readonly List<(double Value, (int At, double Size)[] Causes, int Run, double Weight)> _laps = [];
    private int _runs;

    public LapModel(int causes)
    {
        (_expected, _spread) = (new double[causes], new double[causes]);
        Array.Fill(_spread, Open);
    }

    /// <summary>What a cause is expected to do, and how sure that is.</summary>
    public void Expect(int cause, double effect, double spread) => (_expected[cause], _spread[cause]) = (effect, spread);

    /// <param name="run">Number of the run the lap belongs to, from 0.</param>
    /// <param name="causes">How much of which cause was in it, every cause at most once. All others were not: after a season there are a hundred, and a lap knows ten.</param>
    public void Add(double value, int run, params (int At, double Size)[] causes)
    {
        _runs = Math.Max(_runs, run + 1);
        foreach (var (at, size) in causes) value -= _expected[at] * size;
        _laps.Add((value, causes, run, 1));
    }

    /// <param name="noise">Usual spread from lap to lap.</param>
    /// <param name="sure">How sure that is: 0.35 = right within a third in two of three cases.</param>
    /// <param name="runNoise">Usual difference between two runs with nothing changed.</param>
    /// <param name="mistakesHappen">False when a lap far from the others is no accident but the very thing that is measured.</param>
    public Estimate Solve(double noise, double sure, double runNoise, bool mistakesHappen = true)
    {
        if (mistakesHappen) Weigh(noise, runNoise);
        var sums = new Sums(this);
        var parts = new List<(double Log, double Mean, double Deviation, double Noise)>();
        var none = new List<double>();
        for (var step = -2.4; step < 2.5; step += 0.8)
        {
            for (var k = 0; k < RunSteps.Length; k++)
            {
                var spread = noise * Math.Exp(step * sure);
                var (fit, seen, variance) = sums.Solve(spread, runNoise * RunSteps[k]);
                fit += Math.Log(RunShares[k]) - (step * step / 2);
                none.Add(fit + LogBell(seen, variance));
                for (var i = 0; i < Sizes.Length; i++)
                {
                    var size = _spread[0] * _spread[0] * Sizes[i] * Sizes[i];
                    var pull = size / (size + variance);
                    parts.Add((fit + Math.Log(SizeShares[i]) + LogBell(seen, variance + size), seen * pull, Math.Sqrt(variance * pull), spread));
                }
            }
        }
        var best = parts.Max(part => part.Log);
        var shares = parts.Select(part => (Share: Math.Exp(part.Log - best), part.Mean, part.Deviation, part.Noise)).ToList();
        var sum = shares.Sum(part => part.Share);
        return new Estimate(shares.Sum(part => part.Share * part.Mean) / sum, Border(shares, sum * 0.05), Border(shares, sum * 0.95), 1 - (Below(shares, 0) / sum),
            sum / none.Sum(fit => Math.Exp(fit - best)), shares.Sum(part => part.Share * part.Noise) / sum);
    }

    /// <summary>What the other causes did, at the usual noise.</summary>
    public double[] Effects(double noise, double runNoise)
    {
        var effects = new Sums(this).Effects(noise, runNoise);
        for (var i = 0; i < effects.Length; i++) effects[i] += _expected[i];
        return effects;
    }

    /// <summary>How exactly the laps that were added can tell cause 0, whatever their times are: 1 / variance.</summary>
    public double Sharpness(double noise, double runNoise) => 1 / new Sums(this).Solve(noise, runNoise).Variance;

    /// <summary>Cause 0 at a known noise and without any expectation about its size.</summary>
    public (double Seen, double Variance) Plain(double noise, double runNoise)
    {
        Weigh(noise, runNoise);
        var (_, seen, variance) = new Sums(this).Solve(noise, runNoise);
        return (seen, variance);
    }

    private void Weigh(double noise, double runNoise)
    {
        var laps = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_laps);
        var away = new double[laps.Length];
        for (var round = 0; round < 3; round++)
        {
            var sums = new Sums(this);
            var effects = sums.Effects(noise, runNoise);
            for (var i = 0; i < laps.Length; i++) away[i] = laps[i].Value - laps[i].Causes.Sum(cause => cause.Size * effects[cause.At]) - sums.OfRun(laps[i].Run, effects, noise, runNoise);
            var sizes = away.Select(Math.Abs).Order().ToArray();
            // The middle one of few laps says little: the usual noise counts like five laps of its own.
            var seen = ((sizes.Length * 1.4826 * sizes[sizes.Length / 2]) + (5 * noise)) / (sizes.Length + 5);
            for (var i = 0; i < laps.Length; i++) laps[i].Weight = Math.Min(1, Far * Far * seen * seen / (away[i] * away[i]));
        }
    }

    private static double LogBell(double away, double variance) => -((away * away / variance) + Math.Log(variance)) / 2;

    private static double Below(List<(double Share, double Mean, double Deviation, double Noise)> parts, double border) => parts.Sum(part => part.Share * Normal.Below((border - part.Mean) / part.Deviation));

    /// <summary>The number that has this much below it.</summary>
    private static double Border(List<(double Share, double Mean, double Deviation, double Noise)> parts, double share)
    {
        var (low, high) = (parts.Min(part => part.Mean - (5 * part.Deviation)), parts.Max(part => part.Mean + (5 * part.Deviation)));
        for (var i = 0; i < 40; i++)
        {
            var middle = (low + high) / 2;
            if (Below(parts, middle) < share) low = middle;
            else high = middle;
        }
        return (low + high) / 2;
    }

    /// <summary>The laps added up once, so that every assumed noise costs only a small system of equations.</summary>
    private sealed class Sums
    {
        private readonly LapModel _model;
        private readonly int _size;
        /// <summary>Causes times causes, causes times value, value times value; the last two also for every run.</summary>
        private readonly double[] _square, _right, _ofRun, _rightOfRun, _weightOfRun;
        private readonly int[][] _causesOfRun;
        private readonly double _values;
        /// <summary>Written anew for every noise that is tried.</summary>
        private readonly double[] _triangle, _effects, _unit;

        public Sums(LapModel model)
        {
            (_model, _size) = (model, model._expected.Length);
            (_square, _right) = (new double[_size * _size], new double[_size]);
            (_triangle, _effects, _unit) = (new double[_size * _size], new double[_size], new double[_size]);
            (_ofRun, _rightOfRun, _weightOfRun) = (new double[model._runs * _size], new double[model._runs], new double[model._runs]);
            var causesOf = model._laps.ToLookup(lap => lap.Run, lap => lap.Causes);
            _causesOfRun = [.. Enumerable.Range(0, model._runs).Select(run => causesOf[run].SelectMany(causes => causes).Select(cause => cause.At).Distinct().ToArray())];
            foreach (var (value, causes, run, weight) in model._laps)
            {
                _values += weight * value * value;
                _rightOfRun[run] += weight * value;
                _weightOfRun[run] += weight;
                foreach (var (i, size) in causes)
                {
                    var part = weight * size;
                    _right[i] += part * value;
                    _ofRun[(run * _size) + i] += part;
                    foreach (var (k, other) in causes)
                        if (k <= i) _square[(i * _size) + k] += part * other;
                }
            }
        }

        private static double Dot(double[] a, double[] b)
        {
            var sum = 0.0;
            for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
            return sum;
        }

        /// <summary>How well this noise explains the laps (logarithm), and what the laps alone, without any expectation, say about cause 0.</summary>
        public (double Fit, double Seen, double Variance) Solve(double noise, double runNoise)
        {
            const double open = Open * Open;
            var (log, left) = Equations(noise, runNoise);
            Array.Clear(_unit);
            _unit[0] = 1;
            Forward(_unit);
            var with = Dot(_unit, _unit);
            var variance = 1 / Math.Max(1e-9, (1 / with) - (1 / open));
            var seen = _effects[0] * variance / with;
            return (-((log + left) / 2) - LogBell(seen, variance + open), seen, variance);
        }

        public double[] Effects(double noise, double runNoise)
        {
            Equations(noise, runNoise);
            return _effects;
        }

        /// <summary>What this run has of its own.</summary>
        public double OfRun(int run, double[] effects, double noise, double runNoise)
        {
            var left = _rightOfRun[run];
            foreach (var i in _causesOfRun[run]) left -= _ofRun[(run * _size) + i] * effects[i];
            return left * Pull(run, noise, runNoise);
        }

        private double Pull(int run, double noise, double runNoise) => runNoise * runNoise / ((noise * noise) + (_weightOfRun[run] * runNoise * runNoise));

        /// <summary>Works out the effects of all causes at this noise.</summary>
        /// <returns>Two parts of how badly the noise explains the laps: its size, and what is left unexplained.</returns>
        private (double Log, double Left) Equations(double noise, double runNoise)
        {
            _square.CopyTo(_triangle, 0);
            _right.CopyTo(_effects, 0);
            var (values, log, precision) = (_values, 0.0, 1 / (noise * noise));
            for (var run = 0; run < _weightOfRun.Length && runNoise > 0; run++)
            {
                if (_weightOfRun[run] == 0) continue;
                var pull = Pull(run, noise, runNoise);
                values -= pull * _rightOfRun[run] * _rightOfRun[run];
                log += Math.Log(1 + (_weightOfRun[run] * runNoise * runNoise * precision));
                foreach (var i in _causesOfRun[run])
                {
                    var part = pull * _ofRun[(run * _size) + i];
                    _effects[i] -= part * _rightOfRun[run];
                    foreach (var k in _causesOfRun[run])
                        if (k <= i) _triangle[(i * _size) + k] -= part * _ofRun[(run * _size) + k];
                }
            }
            log += _model._laps.Count * Math.Log(noise * noise);
            for (var i = 0; i < _size; i++)
            {
                for (var k = 0; k <= i; k++) _triangle[(i * _size) + k] *= precision;
                var spread = i == 0 ? Open : _model._spread[i];
                _triangle[(i * _size) + i] += 1 / (spread * spread);
                _effects[i] *= precision;
                log += 2 * Math.Log(spread);
            }
            log += Split();
            Forward(_effects);
            var left = (values * precision) - Dot(_effects, _effects);
            Backward(_effects);
            return (log, left);
        }

        /// <summary>Cholesky: the matrix becomes a triangle times itself. Returns the logarithm of its determinant.</summary>
        private double Split()
        {
            var log = 0.0;
            for (var i = 0; i < _size; i++)
            {
                for (var k = 0; k <= i; k++)
                {
                    var sum = _triangle[(i * _size) + k];
                    for (var j = 0; j < k; j++) sum -= _triangle[(i * _size) + j] * _triangle[(k * _size) + j];
                    _triangle[(i * _size) + k] = i == k ? Math.Sqrt(Math.Max(sum, 1e-12)) : sum / _triangle[(k * _size) + k];
                }
                log += 2 * Math.Log(_triangle[(i * _size) + i]);
            }
            return log;
        }

        private void Forward(double[] values)
        {
            for (var i = 0; i < _size; i++)
            {
                for (var k = 0; k < i; k++) values[i] -= _triangle[(i * _size) + k] * values[k];
                values[i] /= _triangle[(i * _size) + i];
            }
        }

        private void Backward(double[] values)
        {
            for (var i = _size - 1; i >= 0; i--)
            {
                for (var k = i + 1; k < _size; k++) values[i] -= _triangle[(k * _size) + i] * values[k];
                values[i] /= _triangle[(i * _size) + i];
            }
        }
    }
}

/// <summary>The bell curve.</summary>
internal static class Normal
{
    /// <summary>Share below x, right to seven digits.</summary>
    public static double Below(double x)
    {
        var t = 1 / (1 + (0.2316419 * Math.Abs(x)));
        var tail = 0.3989422804 * Math.Exp(-x * x / 2) * t * (0.319381530 + (t * (-0.356563782 + (t * (1.781477937 + (t * (-1.821255978 + (t * 1.330274429))))))));
        return x > 0 ? 1 - tail : tail;
    }
}
