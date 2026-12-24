set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Strangers -c Release -v q --nologo 2>&1 | tail -3
cat > plant.ps1 <<'P'
$ErrorActionPreference = 'Continue'
Add-Type -TypeDefinition @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  delegate bool E(IntPtr w, IntPtr l);
  [DllImport("user32")] static extern bool EnumWindows(E e, IntPtr l);
  [DllImport("user32")] static extern bool EnumChildWindows(IntPtr p, E e, IntPtr l);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder t, int n);
  [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder t, int n);
  [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint p);
  [DllImport("shell32",CharSet=CharSet.Unicode)] public static extern IntPtr ShellExecute(IntPtr w, string verb, string file, string args, string folder, int show);
  static string One(IntPtr w){ var t=new StringBuilder(200); GetWindowText(w,t,200); var c=new StringBuilder(200); GetClassName(w,c,200); uint p; GetWindowThreadProcessId(w,out p); string n="?"; try{ n=System.Diagnostics.Process.GetProcessById((int)p).ProcessName;}catch{} return n+" | "+c+" | "+t; }
  public static List<string> All() { var r = new List<string>(); EnumWindows((w,l)=>{ if(IsWindowVisible(w)){ r.Add(One(w)); var c=new StringBuilder(200); GetClassName(w,c,200); if (c.ToString()=="ApplicationFrameWindow") EnumChildWindows(w,(k,m)=>{ r.Add("      child "+One(k)); return true;}, IntPtr.Zero); } return true;}, IntPtr.Zero); return r; }
}
'@
"--- a notepad.exe that lies in the folder from which the app was started"
$d = New-Item -ItemType Directory "$PWD\Downloads" -Force
$from = Get-ChildItem tools\Wsr.Strangers\bin -Recurse -Filter Wsr.Strangers.exe | Select-Object -First 1
Copy-Item "$($from.DirectoryName)\*" $d -Recurse
Copy-Item $from.FullName "$d\notepad.exe"
'text' | Set-Content "$d\report.txt"
[Environment]::CurrentDirectory = $d.FullName
Set-Location $d
foreach ($folder in $null, [Environment]::SystemDirectory) {
  $r = [W]::ShellExecute([IntPtr]::Zero, 'open', 'notepad.exe', "`"$d\report.txt`"", $folder, 1)
  Start-Sleep 5
  "folder '$folder' -> $r"
  Get-Process notepad -ErrorAction SilentlyContinue | ForEach-Object { "   runs: $($_.Path)" }
  Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process
  Start-Sleep 1
}
"--- windows of store apps"
Start-Process 'windowsdefender:'; Start-Sleep 10
[W]::All()
P
powershell -NoProfile -ExecutionPolicy Bypass -File plant.ps1
