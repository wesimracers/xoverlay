set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|wesimracers" | tail -3
cat > e2e.ps1 <<'PS'
$ErrorActionPreference = 'Stop'
Add-Type -Namespace W -Name U -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public struct R { public int L, T, Rr, B; }
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] public static extern System.IntPtr FindWindowW(string c, string t);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr w, out R r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr w, System.IntPtr a, int x, int y, int cx, int cy, uint f);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr w, int c);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsZoomed(System.IntPtr w);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr w);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PostMessageW(System.IntPtr w, uint m, System.IntPtr a, System.IntPtr b);
'@
$exe = (Resolve-Path out/app/wesimracers.exe).Path
$data = Join-Path $env:TEMP 'wsr-e2e'
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $data | Out-Null
function Wait-Window { for ($i = 0; $i -lt 200; $i++) { $w = [W.U]::FindWindowW('wesimracers.window', $null); if ($w -ne [IntPtr]::Zero -and [W.U]::IsWindowVisible($w)) { Start-Sleep -Milliseconds 700; return $w }; Start-Sleep -Milliseconds 100 }; throw 'no window' }
function Say-Place($w, $what) { $r = New-Object W.U+R; [void][W.U]::GetWindowRect($w, [ref]$r); "{0,-60} {1},{2} {3}x{4} maximised={5}" -f $what, $r.L, $r.T, ($r.Rr - $r.L), ($r.B - $r.T), [W.U]::IsZoomed($w) }
function Start-It { Start-Process $exe -ArgumentList '--data', $data, '--no-sound'; Wait-Window }
function End-It { $p = Start-Process $exe -ArgumentList '--close' -PassThru -Wait; "ended: $($p.ExitCode)" }
$w = Start-It
Say-Place $w 'first start'
foreach ($i in 1..60) { [void][W.U]::SetWindowPos($w, [IntPtr]::Zero, 100 - $i, 90 - $i, 900, 610, 0x14) }
Start-Sleep -Seconds 1
Say-Place $w 'he has moved it'
"file while it is open: $(Test-Path "$data\window.json")"
End-It
Get-Content "$data\window.json"
$w = Start-It
Say-Place $w 'after the program has ended and started again'
[void][W.U]::ShowWindow($w, 3); Start-Sleep -Milliseconds 500
[void][W.U]::PostMessageW($w, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep -Seconds 1
"window closed, program runs: $([W.U]::FindWindowW('wesimracers.window', $null) -eq [IntPtr]::Zero) $((Get-Process wesimracers).Count)"
[void][W.U]::PostMessageW([W.U]::FindWindowW('wesimracers.host', $null), 0x8003, [IntPtr]::Zero, [IntPtr]::Zero)
$w = Wait-Window
Say-Place $w 'from the sign beside the clock, it was maximised'
[void][W.U]::PostMessageW([W.U]::FindWindowW('wesimracers.host', $null), 0x8003, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep -Milliseconds 700
Say-Place $w 'the sign once more while it is open'
[void][W.U]::ShowWindow($w, 9); Start-Sleep -Milliseconds 700
Say-Place $w 'made small again'
End-It
Set-Content "$data\window.json" '{"places":[{"scr'
$w = Start-It
Say-Place $w 'with a broken file'
End-It
Get-ChildItem $data | Select-Object -ExpandProperty Name
Get-Content "$data\logs\*.log" | Select-String -Pattern 'error|window' | Select-Object -First 8
PS
powershell -NoProfile -ExecutionPolicy Bypass -File e2e.ps1
out/app/wesimracers.exe --check out/check; cat out/check/check.txt
rm -rf out/app
