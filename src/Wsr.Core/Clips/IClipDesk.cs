using System.Text;

namespace Wsr.Core.Clips;

public enum ClipPhase : byte
{
    Off,
    /// <summary>For a game with a session.</summary>
    Waiting,
    Starting, Filming,
    /// <summary>It cannot film, <see cref="ClipNow.Text"/> says why.</summary>
    Stopped,
}

/// <param name="Text">What is wrong and what helps. Empty = nothing.</param>
/// <param name="Last">The film that was saved last. Empty = none since the start.</param>
public sealed record ClipNow(ClipPhase Phase, string Text = "", string Last = "")
{
    /// <summary>It is on its way to the disk.</summary>
    public bool IsSaving { get; init; }
}

/// <summary>What the card about the last seconds needs from the app.</summary>
public interface IClipDesk
{
    ClipNow Now { get; }

    /// <summary>Where the films go.</summary>
    string Folder { get; }

    /// <summary>In pixels, of the film: the part of the screen that is filmed, made smaller where an encoder cannot be so wide.</summary>
    (int Width, int Height) Size { get; }

    /// <summary>In pixels, of the whole screen that the film is taken from.</summary>
    (int Width, int Height) Screen { get; }

    void OpenFolder();

    /// <summary>The film that was saved last, in the program that he has for films.</summary>
    void Play();
}

public static class ClipName
{
    /// <summary>"2026-12-26 08-11-59 Road America.mp4": in a folder they lie in the order in which they happened.</summary>
    /// <param name="where">The track, empty when nobody knows.</param>
    /// <param name="what">"incident", when it was saved by itself.</param>
    public static string Of(DateTime at, string where, string what = "")
    {
        const int longest = 60;
        var name = new StringBuilder(at.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
        var place = new string([.. where.Where(static letter => !char.IsControl(letter) && !"\\/:*?\"<>|".Contains(letter, StringComparison.Ordinal))]).Trim(' ', '.');
        if (place.Length > 0) name.Append(' ').Append(place.AsSpan(0, Math.Min(place.Length, longest)).TrimEnd(' ').TrimEnd('.'));
        if (what.Length > 0) name.Append(", ").Append(what);
        return name.Append(".mp4").ToString();
    }
}
