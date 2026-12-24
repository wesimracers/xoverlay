set -o pipefail
mkdir -p out
cat > look.ps1 <<'P'
$ErrorActionPreference = 'Continue'
Add-Type -TypeDefinition @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  delegate bool E(IntPtr w, IntPtr l);
  [DllImport("user32")] static extern bool EnumWindows(E e, IntPtr l);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder t, int n);
  [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder t, int n);
  [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint p);
  [DllImport("user32")] static extern IntPtr GetWindowLongPtr(IntPtr w, int i);
  public static List<string> All() { var r = new List<string>(); EnumWindows((w,l)=>{ if(IsWindowVisible(w)){ var t=new StringBuilder(200); GetWindowText(w,t,200); var c=new StringBuilder(200); GetClassName(w,c,200); uint p; GetWindowThreadProcessId(w,out p); string n="?"; try{ n=System.Diagnostics.Process.GetProcessById((int)p).ProcessName;}catch{} r.Add(n+" | "+c+" | "+t+" | ex "+GetWindowLongPtr(w,-20).ToInt64().ToString("X")); } return true;}, IntPtr.Zero); return r; }
}
'@
function Shot($name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$PWD/out/$name.png")
}
"--- windows before"; [W]::All()
"--- security programs that exist"
foreach ($n in 'consent','CredentialUIBroker','LogonUI','LockApp','SecurityHealthHost','SecurityHealthSystray','SecHealthUI','smartscreen','CHXSmartScreen','bdeunlock','fvenotify','PickerHost','CredentialEnrollmentManager','WindowsActionDialog','UserAccountControlSettings','wlrmdr','AuthHost','rundll32','dllhost','PasswordOnWakeSettingFlyout','EASPolicyManagerBrokerHost','LsaIso','Microsoft.AAD.BrokerPlugin','CloudExperienceHostBroker') {
  $f = Get-ChildItem "C:\Windows\System32\$n.exe","C:\Windows\SystemApps\*\$n.exe","C:\Windows\System32\SecurityHealth\*\$n.exe","C:\Program Files\WindowsApps\*\$n.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($f) { "$n : $($f.FullName) : $($f.VersionInfo.FileDescription)" } else { "$n : none" }
}
"--- all system apps"; Get-ChildItem C:\Windows\SystemApps -Recurse -Filter *.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.Name } | Sort-Object -Unique
"--- firewall"
Get-NetFirewallProfile | Select-Object Name, Enabled, NotifyOnListen | Format-Table | Out-String
Set-NetFirewallProfile -All -Enabled True -NotifyOnListen True
Get-NetFirewallProfile | Select-Object Name, Enabled, NotifyOnListen | Format-Table | Out-String
$src = 'using System.Net; using System.Net.Sockets; using System.Threading; public class P { public static void Main() { var l = new TcpListener(IPAddress.Any, 45678); l.Start(); Thread.Sleep(40000); } }'
Add-Type -TypeDefinition $src -OutputAssembly "$PWD\racetool.exe" -OutputType ConsoleApplication
$p = Start-Process "$PWD\racetool.exe" -PassThru -WindowStyle Hidden
Start-Sleep 12
"--- windows after a program has begun to listen"; [W]::All(); Shot 'listens'
Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match 'irewall' } | ForEach-Object { "$($_.Name) : $($_.CommandLine)" }
"--- the dialog itself"
$q = Start-Process rundll32.exe -ArgumentList 'C:\Windows\system32\FirewallControlPanel.dll,ShowNotificationDialog','/configure','/ETOnly','0','/OnProfiles','6','/OtherAllowed','0','/OtherBlocked','0','/OtherEdgeAllowed','0','/NewBlocked','4',"`"$PWD\racetool.exe`"" -PassThru
Start-Sleep 6
[W]::All(); Shot 'dialog'
$q, $p | Where-Object { -not $_.HasExited } | Stop-Process
P
powershell -NoProfile -ExecutionPolicy Bypass -File look.ps1
