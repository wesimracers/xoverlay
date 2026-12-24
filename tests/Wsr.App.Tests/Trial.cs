using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Wsr.App.Host;

namespace Wsr.App.Tests;

/// <summary>For one trial on the build machine.</summary>
public sealed class Trial
{
    private static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "wsr-trial-" + Guid.NewGuid().ToString("N"));

    private static void Say(string what) => File.AppendAllText(Environment.GetEnvironmentVariable("SAID")!, what + "\n");

    private static string Rights(string path)
    {
        const AccessControlSections all = AccessControlSections.Owner | AccessControlSections.Access;
        return (Directory.Exists(path) ? new DirectoryInfo(path).GetAccessControl(all) : (FileSystemSecurity)new FileInfo(path).GetAccessControl(all)).GetSecurityDescriptorSddlForm(all).Replace(Me, "ME");
    }

    [Fact]
    public void How_long_a_big_folder_takes()
    {
        var folder = Path.Combine(Root, "big");
        DataHome.Allow(folder, [Me]);
        for (var i = 0; i < 4000; i++)
        {
            var one = Directory.CreateDirectory(Path.Combine(folder, "knowledge", $"track{i % 80}", $"car{i % 40}"));
            File.WriteAllText(Path.Combine(one.FullName, $"{i}.json"), "x");
        }
        var watch = Stopwatch.StartNew();
        DataHome.Allow(folder, [Me]);
        Say($"4000 files take {watch.ElapsedMilliseconds} ms");
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Links_lead_nowhere()
    {
        var folder = Path.Combine(Root, "linked");
        foreach (var kind in new[] { "J", "D" })
        {
            var outside = Path.Combine(Root, "outside" + kind);
            DataHome.Allow(outside, [Me, Me[..(Me.LastIndexOf('-') + 1)] + "4711"]);
            Directory.CreateDirectory(Path.Combine(outside, "deep"));
            DataHome.Allow(Path.Combine(outside, "deep"), [Me]);
            DataHome.Allow(folder, [Me]);
            Directory.CreateDirectory(Path.Combine(folder, "knowledge"));
            Process.Start("cmd", $"/c mklink /{kind} \"{Path.Combine(folder, "knowledge", "to" + kind)}\" \"{outside}\"").WaitForExit();
            var (before, deep) = (Rights(outside), Rights(Path.Combine(outside, "deep")));
            Say($"link {kind} is there: {Directory.Exists(Path.Combine(folder, "knowledge", "to" + kind, "deep"))}");
            DataHome.Allow(folder, [Me]);
            Say($"link {kind}: behind it {(Rights(outside) == before ? "unchanged" : $"CHANGED to {Rights(outside)}")}, deeper {(Rights(Path.Combine(outside, "deep")) == deep ? "unchanged" : $"CHANGED to {Rights(Path.Combine(outside, "deep"))}")}");
        }
    }
}
