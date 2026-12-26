Add-Type -ReferencedAssemblies System.Drawing, System.Windows.Forms @'
using System; using System.Text; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
public static class Probe {
  public struct R { public int L, T, Rt, B; }
  public delegate void Ev(IntPtr hook, uint what, IntPtr w, int obj, int child, uint thread, uint time);
  public delegate bool En(IntPtr w, IntPtr l);
  [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Ev f, uint p, uint t, uint flags);
  [DllImport("user32")] static extern bool EnumWindows(En f, IntPtr l);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int n);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
  [DllImport("user32")] static extern bool GetWindowRect(IntPtr w, out R r);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint p);
  [DllImport("user32")] static extern bool SetWindowPos(IntPtr w, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32")] static extern IntPtr GetWindowLongPtr(IntPtr w, int i);
  [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr w, int a, out int v, int s);
  static Ev keep; static Stopwatch clock = Stopwatch.StartNew(); public static bool MoveAway; public static List<string> Said = new List<string>();
  static string Text(IntPtr w) {
    var c = new StringBuilder(200); GetClassName(w, c, 200); var t = new StringBuilder(200); GetWindowText(w, t, 200); R r; GetWindowRect(w, out r); uint p; GetWindowThreadProcessId(w, out p); int cl = 0; DwmGetWindowAttribute(w, 14, out cl, 4);
    string n = ""; try { n = Process.GetProcessById((int)p).ProcessName; } catch {}
    return string.Format("{0} class={1} title={2} at={3},{4} size={5}x{6} visible={7} cloaked={8} ex={9:X}", n, c, t, r.L, r.T, r.Rt - r.L, r.B - r.T, IsWindowVisible(w), cl, GetWindowLongPtr(w, -20).ToInt64());
  }
  public static void Run(int ms) {
    if (keep == null) { keep = (h, what, w, obj, child, th, time) => { if (obj != 0 || child != 0 || w == IntPtr.Zero) return; if (what != 0x8002 && what != 0x8003 && what != 0x800B && what != 0x8017 && what != 0x8018 && what != 3) return; string s = Text(w); if (!s.Contains("CoreWindow")) return; Said.Add(clock.ElapsedMilliseconds + " " + what.ToString("X") + " " + s);
        if (MoveAway && s.Contains("ShellExperienceHost") && (what == 0x8018 || what == 0x8002 || what == 0x800B) ) { R r; GetWindowRect(w, out r); if (r.L > -20000) { bool ok = SetWindowPos(w, IntPtr.Zero, -30000, -30000, 0, 0, 0x4015); Said.Add(clock.ElapsedMilliseconds + "   moved " + ok); } } };
      SetWinEventHook(3, 3, IntPtr.Zero, keep, 0, 0, 0); SetWinEventHook(0x8000, 0x8018, IntPtr.Zero, keep, 0, 0, 0); }
    long end = clock.ElapsedMilliseconds + ms; while (clock.ElapsedMilliseconds < end) { Application.DoEvents(); Thread.Sleep(5); }
  }
  public static void All(string tag) { EnumWindows((w, l) => { var s = Text(w); if (s.Contains("ShellExperienceHost") || s.Contains("New notification")) Said.Add(tag + " " + s); return true; }, IntPtr.Zero);
    for (IntPtr w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, "Windows.UI.Core.CoreWindow", null)) Said.Add(tag + " core " + Text(w)); }
  public static void Shot(string f) { var b = Screen.PrimaryScreen.Bounds; using (var m = new System.Drawing.Bitmap(b.Width, b.Height)) { using (var g = System.Drawing.Graphics.FromImage(m)) g.CopyFromScreen(b.Location, System.Drawing.Point.Empty, b.Size); m.Save(f); } }
}
'@
[void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
[void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
function Show-Toast([string]$text) {
  $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
  $xml.LoadXml("<toast><visual><binding template='ToastGeneric'><text>$text</text><text>An invented notification</text></binding></visual></toast>")
  $id = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
  $n = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($id)
  "setting: $($n.Setting)"
  $n.Show((New-Object Windows.UI.Notifications.ToastNotification $xml))
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class Keys2 { [DllImport("user32")] public static extern void keybd_event(byte k, byte s, uint f, IntPtr e); }'
$A = [Windows.Automation.AutomationElement]
New-Item -ItemType Directory -Force out | Out-Null
# On this machine Windows is set to "do not disturb": switch it off as a person would, in the notification centre.
function Open-Centre { [Keys2]::keybd_event(0x5B,0,0,0); [Keys2]::keybd_event(0x4E,0,0,0); [Keys2]::keybd_event(0x4E,0,2,0); [Keys2]::keybd_event(0x5B,0,2,0) }
Open-Centre; [Probe]::Run(2500); [Probe]::Shot("$PWD/out/0-centre.png"); [Probe]::All('centre')
$all = $A::RootElement.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)
$found = @($all | Where-Object { $_.Current.Name -match 'disturb' })
$found | ForEach-Object { "$($_.Current.Name) / $($_.Current.ControlType.ProgrammaticName) / $($_.Current.AutomationId)" }
foreach ($one in $found) { try { $t = $one.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern); "was $($t.Current.ToggleState)"; if ($t.Current.ToggleState -eq 'On') { $t.Toggle(); 'switched' }; break } catch { try { $one.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); 'pressed'; break } catch { "$_" } } }
[Probe]::Run(800); [Probe]::Shot("$PWD/out/0-after.png"); Open-Centre; [Probe]::Run(1500)
[Probe]::Said.Clear(); [Probe]::All('before')
Show-Toast 'First'; [Probe]::Run(3000); [Probe]::Shot("$PWD/out/1-first.png"); [Probe]::All('first'); [Probe]::Run(6000)
[Probe]::Said.Add('--- now moving away'); [Probe]::MoveAway = $true
Show-Toast 'Second'; [Probe]::Run(3000); [Probe]::Shot("$PWD/out/2-second.png"); [Probe]::All('second'); [Probe]::Run(6000)
[Probe]::Said.Add('--- not any more'); [Probe]::MoveAway = $false
Show-Toast 'Third'; [Probe]::Run(3000); [Probe]::Shot("$PWD/out/3-third.png"); [Probe]::All('third'); [Probe]::Run(2000)
[Probe]::Said
