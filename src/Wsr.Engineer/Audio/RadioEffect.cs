namespace Wsr.Engineer.Audio;

/// <summary>
/// Makes a voice easy to follow over an engine and, if wanted, sound like team radio. Loud and quiet voices come out alike:
/// 18 dB apart in, 3 dB apart out. The numbers were found by measuring how much of a voice survives engine noise (ESTOI):
/// 0.52 with the radio sound, 0.48 without it, 0.46 for the untouched voice.
/// </summary>
/// <param name="radio">How it begins. <see cref="Process"/> can switch.</param>
public sealed class RadioEffect(bool radio = false)
{
    public const int Rate = 24000;
    /// <summary>The voice comes out this many samples late, so the volume is already down when a loud word begins.</summary>
    public const int Delay = 96;

    /// <summary>The loudness is judged every 16 samples: up within 3 ms, down within 90 ms. All is lifted by 17 dB, what is above -34 dB then pressed down.</summary>
    private const int Part = 16;
    private const float Attack = 0.2f, Release = 0.0074f, Threshold = 4e-4f, Lift = 7.08f;
    /// <summary>Hiss of the open channel, and the short louder one when it opens and closes.</summary>
    private const float Hiss = 0.0027f, Burst = 0.05f;
    private const int CloseLength = Rate * 9 / 100;
    private readonly float[] _full = new float[Delay], _thin = new float[Delay];
    private Filter _high = Filter.HighPass(280, 0.707f), _presence = Filter.Peak(2300, 0.8f, 3), _low1 = Filter.LowPass(3800, 0.541f), _low2 = Filter.LowPass(3800, 1.307f);
    private float _sum, _power, _gain = Lift, _slope, _mix = radio ? 1 : 0, _hiss;
    private int _count, _at, _closing;
    private uint _random = 0x2545F491;

    /// <summary>An open channel hisses quietly and closes with a short burst, like a real radio. Only heard with the radio sound.</summary>
    public bool Open
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value) _hiss = Burst;
            _closing = value ? 0 : CloseLength;
        }
    }

    /// <summary>Closes the channel without a sound.</summary>
    public void Mute() => (Open, _closing) = (false, 0);

    /// <summary>Changes the sound in place. Switching <paramref name="radio"/> fades within 20 ms.</summary>
    public void Process(Span<float> sound, bool radio)
    {
        for (var i = 0; i < sound.Length; i++)
        {
            var noise = Noise();
            // A trace of noise keeps the filters away from numbers so small that the processor becomes slow with them.
            var thin = _high.Next(sound[i] + (noise * 1e-9f));
            Follow(thin);
            var clean = _full[_at] * _gain;
            var voice = _presence.Next(_thin[_at] * _gain) * 2;
            (_full[_at], _thin[_at]) = (sound[i], thin);
            _at = (_at + 1) % Delay;
            voice = _low1.Next(_low2.Next((voice / (1 + (0.6f * MathF.Abs(voice)))) + (noise * NextHiss())));
            _mix = Math.Clamp(_mix + (radio ? 0.002f : -0.002f), 0, 1);
            sound[i] = clean + ((voice - clean) * _mix);
        }
    }

    /// <summary>Bends everything above 65% so that nothing ever reaches the end of the scale.</summary>
    public static float Limit(float value)
    {
        const float knee = 0.65f, room = 0.3f;
        var size = MathF.Abs(value);
        return size <= knee ? value : MathF.CopySign(knee + (room * MathF.Tanh((size - knee) / room)), value);
    }

    /// <summary>Measures the loudness and turns the volume against it, five to one.</summary>
    private void Follow(float sample)
    {
        _sum += sample * sample;
        _gain += _slope;
        if (++_count < Part) return;
        var now = _sum / Part;
        (_sum, _count) = (0, 0);
        _power += (now - _power) * (now > _power ? Attack : Release);
        var wanted = _power <= Threshold ? Lift : Lift * MathF.Pow(_power / Threshold, -0.4f);
        _slope = (wanted - _gain) / Part;
    }

    private float NextHiss()
    {
        if (_closing > 0) _closing--;
        var wanted = Open ? Hiss : _closing > 0 ? Burst : 0;
        return _hiss += (wanted - _hiss) * (Open ? 0.0015f : 0.02f);
    }

    /// <summary>White noise from -1 to 1.</summary>
    private float Noise()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (int)_random * (1 / 2147483648f);
    }

    /// <summary>One second-order filter, formulas from Robert Bristow-Johnson's Audio EQ Cookbook.</summary>
    private struct Filter
    {
        private float _b0, _b1, _b2, _a1, _a2, _z1, _z2;

        public static Filter HighPass(float hertz, float q)
        {
            var (cos, alpha) = Angle(hertz, q);
            return Scaled((1 + cos) / 2, -1 - cos, (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
        }

        public static Filter LowPass(float hertz, float q)
        {
            var (cos, alpha) = Angle(hertz, q);
            return Scaled((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
        }

        public static Filter Peak(float hertz, float q, float decibels)
        {
            var (cos, alpha) = Angle(hertz, q);
            var lift = MathF.Pow(10, decibels / 40);
            return Scaled(1 + (alpha * lift), -2 * cos, 1 - (alpha * lift), 1 + (alpha / lift), -2 * cos, 1 - (alpha / lift));
        }

        public float Next(float value)
        {
            var result = (_b0 * value) + _z1;
            _z1 = (_b1 * value) - (_a1 * result) + _z2;
            _z2 = (_b2 * value) - (_a2 * result);
            return result;
        }

        private static (float Cos, float Alpha) Angle(float hertz, float q) => (MathF.Cos(MathF.Tau * hertz / Rate), MathF.Sin(MathF.Tau * hertz / Rate) / (2 * q));

        private static Filter Scaled(float b0, float b1, float b2, float a0, float a1, float a2) => new() { _b0 = b0 / a0, _b1 = b1 / a0, _b2 = b2 / a0, _a1 = a1 / a0, _a2 = a2 / a0 };
    }
}
