using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Doctor;

namespace Wsr.App.Tests;

/// <summary>For one trial on the build machine.</summary>
public sealed class Trial
{
    [Fact]
    public void Look()
    {
        var said = new List<string>();
        var xml = WindowsLog.LastCrash("wesimracers.exe", DateTimeOffset.Now.AddMinutes(-20));
        said.Add($"entry: {xml}");
        said.Add($"fault: {(xml is null ? null : Fault.OfWindows(xml))} {string.Join(" / ", xml is null ? [] : Fault.OfWindows(xml)?.Where ?? [])}");
        said.Add($"power: {DoctorService.PowerNow()}, microphone blocked: {DoctorService.MicrophoneIsBlocked()}");
        foreach (var length in new[] { 1000, 2000, 2080, 2084, 2200, 6000 })
        {
            const string start = "http://127.0.0.1:1/?x=";
            said.Add($"address of {length} letters: ShellExecute says {Shell32.ShellExecute(0, "open", start + new string('a', length - start.Length), null, null, 1)}, error {System.Runtime.InteropServices.Marshal.GetLastSystemError()}");
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("SAID")!, said);
    }
}
