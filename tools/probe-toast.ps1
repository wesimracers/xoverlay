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

New-Item -ItemType Directory -Force out | Out-Null
$sub = 'Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.donotdisturb.quiethourssettings\windows.data.donotdisturb.quiethourssettings'
function Read-Now { $k = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($sub); if (-not $k) { 'no key'; return }; $d = $k.GetValue('Data'); $k.Close(); $t = [Text.Encoding]::Unicode.GetString($d, 27, $d.Length - 27 - 7); "$($d.Length) bytes, $($t.Substring(0, [Math]::Min(44, $t.Length)))" }
function Write-Profile([string]$name) {
  $text = [Text.Encoding]::Unicode.GetBytes("Microsoft.QuietHoursProfile.$name")
  $inner = New-Object Collections.Generic.List[byte]; $inner.AddRange([byte[]](0x43,0x42,0x01,0x00,0xC2,0x0A,0x01,0xD2,0x14,($text.Length / 2))); $inner.AddRange([byte[]]$text); $inner.AddRange([byte[]](0xCA,0x28,0,0))
  $all = New-Object Collections.Generic.List[byte]; $all.AddRange([byte[]](0x43,0x42,0x01,0x00,0x0A,0x00,0x2A,0x06))
  $time = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); while ($time -ge 128) { $all.Add([byte](($time -band 127) -bor 128)); $time = $time -shr 7 }; $all.Add([byte]$time)
  $all.AddRange([byte[]](0x2A,0x2B,0x0E,$inner.Count)); $all.AddRange($inner); $all.AddRange([byte[]](0,0,0))
  $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($sub); $k.SetValue('Data', $all.ToArray(), 'Binary'); $k.Close(); "wrote $name, $($all.Count) bytes; reads $(Read-Now)"
}
function Try-It([string]$name, [string]$text) { [Probe]::Said.Clear(); Show-Toast $text | Out-Null; [Probe]::Run(3000); [Probe]::Shot("$PWD/out/$name.png"); $n = @([Probe]::Said | Where-Object { $_ -match ' 8018 .*New notification' }).Count; "$name : the notification came up $n time(s)"; [Probe]::Run(6000) }
"at the start: $(Read-Now)"
Write-Profile 'Unrestricted'; [Probe]::Run(1500); Try-It '2-free' 'Two'
Write-Profile 'AlarmsOnly'; [Probe]::Run(1500); Try-It '3-alarms' 'Three'
Write-Profile 'Unrestricted'; [Probe]::Run(1500); Try-It '4-free' 'Four'
Write-Profile 'PriorityOnly'; [Probe]::Run(1500); Try-It '5-priority' 'Five'
Write-Profile 'Unrestricted'; [Probe]::Run(1500); Try-It '6-free' 'Six'
$p = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
if (-not (Test-Path $p)) { New-Item $p -Force | Out-Null }
Set-ItemProperty $p -Name NOC_GLOBAL_SETTING_TOASTS_ENABLED -Value 0 -Type DWord; [Probe]::Run(1000); Try-It '7-noc-off' 'Seven'
Remove-ItemProperty $p -Name NOC_GLOBAL_SETTING_TOASTS_ENABLED
$q = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications'
Set-ItemProperty $q -Name ToastEnabled -Value 0 -Type DWord; [Probe]::Run(1000); Try-It '8-toast-off' 'Eight'
Set-ItemProperty $q -Name ToastEnabled -Value 1 -Type DWord; [Probe]::Run(1000); Try-It '9-toast-on' 'Nine'
