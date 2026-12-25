using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>A mouth that needs as long for a sentence as a real one, on the clock of the race.</summary>
internal sealed class StageLine : IVoiceLine
{
    private double _now, _from, _until;
    private Call? _call;

    /// <summary>Seconds until the first sound, and whether the driver holds the talk button.</summary>
    public float Lead { get; init; } = 0.25f;
    public bool Listening { get; set; }
    /// <summary>The voice is broken: nothing is ever said.</summary>
    public bool Broken { get; set; }

    public List<(double From, double Until, string Text, Call Call)> Heard { get; } = [];
    public List<Call> Prepared { get; } = [];
    public LineState State => Listening ? LineState.Listening : _call is not null ? LineState.Speaking : LineState.Silent;
    public Spoken? Last { get; private set; }

    public void Prepare(Call call) => Prepared.Add(call);

    public void Say(Call call)
    {
        if (_call is not null) Stop();
        if (Broken) return;
        (_call, _from, _until) = (call, _now + Lead, _now + Lead + SecondsOf(call));
    }

    public void Stop()
    {
        if (_call is not { } call) return;
        var share = Math.Clamp((_now - _from) / Math.Max(0.1, _until - _from), 0, 1);
        End(call.Line!.Text[..(int)(call.Line.Text.Length * share)], whole: false);
    }

    /// <summary>Time goes on. Before every look of the director.</summary>
    public void Step(double now)
    {
        _now = now;
        if (_call is { } call && now >= _until) End(call.Line!.Text, whole: true);
    }

    private static float SecondsOf(Call call) => call.Line!.Seconds + (call.Note is { } note ? note.Pcm.Length / 2f / note.SampleRate : 0);

    private void End(string text, bool whole)
    {
        var call = _call!;
        _call = null;
        Last = new Spoken(text, call, whole, _now) { Seconds = (float)Math.Max(0, _now - _from), Facts = call.Line!.Facts };
        if (text.Length > 0) Heard.Add((_from, _now, text, call));
    }
}

/// <summary>The card with the settings for the next stop, as the app keeps it: the game shows them a second after the driver has pressed.</summary>
internal sealed class StageDesk : IPitDesk
{
    public bool Supported { get; set; } = true;
    public PitDeskState State { get; set; }
    public PitProposal? Proposal { get; private set; }
    public double Since { get; set; }
    public int Proposed { get; private set; }

    public void Propose(PitProposal proposal)
    {
        (Proposal, State) = (proposal, PitDeskState.Waiting);
        Proposed++;
    }

    public void Confirm() => State = PitDeskState.Set;

    public void Dismiss() => (Proposal, State) = (null, PitDeskState.Nothing);
}

