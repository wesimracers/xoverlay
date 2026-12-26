using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Guard;

/// <summary>
/// The switch "Do not disturb" of Windows, as the bell beside the clock throws it. Microsoft describes no way for a program to do that, so the part of Windows behind it is asked directly, whatever it answers is
/// checked, and where it does not do what it says it is left alone from then on.
/// </summary>
internal static unsafe class DoNotDisturb
{
    /// <summary>The names under which Windows keeps the two positions. There is a third one, "AlarmsOnly", that is stricter.</summary>
    public const string Off = "Microsoft.QuietHoursProfile.Unrestricted", On = "Microsoft.QuietHoursProfile.PriorityOnly";
    /// <summary>It normally takes some milliseconds, but it is another program that has to answer.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);
    private static readonly Guid Type = new("f53321fa-34f8-4b7f-b9a3-361877cb94cf"), Face = new("6bff4732-81ec-4ffb-ae67-b6c1bc29631f");

    /// <summary>Where it stands now. Null = Windows does not tell.</summary>
    public static string? Now() => Ask(static settings =>
    {
        char* text = null;
        Com.Check(((delegate* unmanaged<nint, char**, int>)Com.Method(settings, 3))(settings, &text));
        return text == null ? null : Com.TakeText(text);
    });

    /// <summary>True when it stands there afterwards. The part of Windows that does it can fall over a moment later: that is a no.</summary>
    public static bool Set(string position)
    {
        if (Ask(settings =>
        {
            fixed (char* text = position) Com.Check(((delegate* unmanaged<nint, char*, int>)Com.Method(settings, 4))(settings, text));
            return "";
        }) is null) return false;
        Thread.Sleep(150);
        return Now() == position;
    }

    private static string? Ask(Func<nint, string?> question)
    {
        // On a thread of its own: whoever asks does not wait longer than this, whatever Windows does.
        var asked = Task.Run(() =>
        {
            nint settings = 0;
            try
            {
                settings = Com.Create(Type, Face);
                return question(settings);
            }
            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException)
            {
                Log.Warn($"do not disturb: {error.Message}");
                return null;
            }
            finally
            {
                Com.Release(ref settings);
            }
        });
        return asked.Wait(Patience) ? asked.Result : null;
    }
}
