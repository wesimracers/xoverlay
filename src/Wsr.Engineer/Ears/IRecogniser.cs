namespace Wsr.Engineer.Ears;

/// <summary>A model that turns a sound into words.</summary>
public interface IRecogniser
{
    /// <summary>What was said, how likely each piece of it is, 0 to 1, and what it may have been instead. That is empty when there is no other guess.</summary>
    /// <param name="sound">Samples from -1 to 1, <see cref="LocalEars.Rate"/>.</param>
    (string Text, float[] Likely, string Other) Hear(ReadOnlySpan<float> sound);
}
