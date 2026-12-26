namespace Wsr.Core.Update;

/// <summary>
/// Which of two versions is the older one. All builds before 0.1.0 were trials and called themselves 1.0.0: they are older than everything. Without this the file that somebody has just fetched would hand over to such a
/// trial that is still installed. So the number 1.0.0 itself stays unused, see tools/Wsr.Sign.
/// </summary>
public static class VersionOrder
{
    public static bool IsTrial(this Version version) => version is { Major: 1, Minor: 0, Build: 0 };

    public static bool IsOlderThan(this Version one, Version other) => Placed(one) < Placed(other);

    private static Version Placed(Version version) => version.IsTrial() ? new Version(0, 0, 0, Math.Max(0, version.Revision)) : version;
}
