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
Add-Type @'
using System; using System.Runtime.InteropServices;
[ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IQuiet { [PreserveSig] int Get([MarshalAs(UnmanagedType.LPWStr)] out string profile); [PreserveSig] int Put([MarshalAs(UnmanagedType.LPWStr)] string profile); }
public static class Quiet {
  [DllImport("user32")] public static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  static IQuiet kept;
  static IQuiet Make() { return kept ?? (kept = (IQuiet)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf")))); }
  public static void Drop() { if (kept != null) Marshal.ReleaseComObject(kept); kept = null; }
  public static string Now() { string p; int r = Make().Get(out p); return r.ToString("X") + " " + p; }
  public static string Set(string p) { int r = Make().Put(p); return "set " + p + ": " + r.ToString("X"); }
}
'@
function Press([byte[]]$keys) { foreach ($k in $keys) { [Quiet]::keybd_event($k,0,0,0) }; [array]::Reverse($keys); foreach ($k in $keys) { [Quiet]::keybd_event($k,0,2,0) } }
function Services { "   " + ((Get-Service Wpn* | ForEach-Object { "$($_.Name)=$($_.Status)" }) -join ' ') + ' pids ' + ((Get-CimInstance Win32_Service -Filter "Name LIKE 'Wpn%'" | ForEach-Object { $_.ProcessId }) -join ',') }
function Try-It([string]$name, [string]$text) { [Probe]::Said.Clear(); try { Show-Toast $text | Out-Null } catch { "   no platform: $($_.Exception.Message.Split("`n")[0])" }; [Probe]::Run(2500); $n = @([Probe]::Said | Where-Object { $_ -match ' 8018 .*New notification' }).Count; "$name : the notification came up $n time(s)"; Services; [Probe]::Run(5500) }
for ($i = 0; $i -lt 40; $i++) { try { Show-Toast 'warm' | Out-Null; break } catch { [Probe]::Run(1500) } }; "platform after $i tries"; Services
Press 0x5B,0x4E; [Probe]::Run(2500); Press 0x20; [Probe]::Run(1000); Press 0x1B; [Probe]::Run(1500)
Try-It '1-free' 'One'
"get only: $([Quiet]::Now())"; Services; Try-It '2-after-get' 'Two'
[Quiet]::Set('Microsoft.QuietHoursProfile.AlarmsOnly'); [Probe]::Run(700); Services; Try-It '3-alarms' 'Three'
[Quiet]::Set('Microsoft.QuietHoursProfile.Unrestricted'); [Probe]::Run(700); Services; Try-It '4-free' 'Four'
[Quiet]::Drop()
"--- log"; Get-WinEvent -FilterHashtable @{ LogName = 'Application', 'System'; StartTime = (Get-Date).AddMinutes(-3) } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Wpn|wpn|QuietHours|svchost' -and $_.LevelDisplayName -ne 'Information' } | Select-Object -First 8 | ForEach-Object { "$($_.TimeCreated.ToString('HH:mm:ss')) $($_.ProviderName) $($_.Id) $($_.Message -replace '\s+', ' ')" }
"--- by hand, for comparison"; Press 0x5B,0x4E; [Probe]::Run(2500); Press 0x20; [Probe]::Run(1000); Press 0x1B; [Probe]::Run(1500); Services
