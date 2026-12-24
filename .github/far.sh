set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head
cat > out/e2e.ps1 <<'PS'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public struct R { public int L, T, Ri, B; } public static class W { [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n); [DllImport("user32")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b); [DllImport("user32")] public static extern bool GetWindowRect(IntPtr w, out R r); [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr w); [DllImport("user32")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags); }'
$out = Join-Path (Get-Location) 'out/e2e'; New-Item -ItemType Directory -Force $out | Out-Null
function Shot($name) { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $p = New-Object System.Drawing.Bitmap $b.Width, $b.Height; [System.Drawing.Graphics]::FromImage($p).CopyFromScreen(0, 0, 0, 0, $p.Size); $p.Save("$out/$name.png") }
function Click($w, $x, $y) { $at = [IntPtr](($y -shl 16) -bor $x); foreach ($m in 0x200, 0x201, 0x202) { [void][W]::PostMessage($w, $m, [IntPtr]([int]($m -eq 0x201)), $at); Start-Sleep -Milliseconds 150 } }
@{ general = @{ firstRunDone = $true } } | ConvertTo-Json | Set-Content -Encoding ascii "$out/settings.json"
$bin = 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64'
Copy-Item "$bin/Wsr.Pretender.exe" "$bin/iRacingSim64DX11.exe" -Force
$game = Start-Process "$bin/iRacingSim64DX11.exe" -ArgumentList 'iracing','scene=dry','at=3000','speed=4','minutes=6','window=no' -PassThru
Start-Sleep 4
$app = Start-Process out/app/wesimracers.exe -ArgumentList '--data', $out -PassThru
Start-Sleep 10
$w = [W]::FindWindow('wesimracers.settings', [NullString]::Value); if ($w -eq [IntPtr]::Zero) { $w = [W]::FindWindow([NullString]::Value, 'wesimracers') }
"window $w"
[void][W]::SetWindowPos($w, [IntPtr](-1), 0, 0, 1024, 740, 0x40)
Start-Sleep 1; Shot 'home'
Click $w 100 170; Start-Sleep 3; Shot 'before'
Click $w 100 210; Start-Sleep 3; Shot 'after-early'
Start-Sleep 200
Shot 'after-late'
[System.Windows.Forms.Clipboard]::Clear()
Click $w 319 654; Start-Sleep 1; Shot 'after-copied'
$image = [System.Windows.Forms.Clipboard]::GetImage()
if ($image) { "clipboard: $($image.Width) x $($image.Height)"; $image.Save("$out/pasted.png") } else { 'clipboard: no picture' }
Click $w 458 654; Start-Sleep 2; Shot 'after-saved'
Get-ChildItem "$out/reports" -Recurse | ForEach-Object { "$($_.Name) $($_.Length)" }
Click $w 100 170; Start-Sleep 3; Shot 'before-late'
$app.Refresh(); "app: processor $($app.TotalProcessorTime.TotalSeconds) s, private memory $([math]::Round($app.PrivateMemorySize64 / 1MB)) MB, ended $($app.HasExited)"
[void][W]::PostMessage([W]::FindWindow('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero)
[void]$app.WaitForExit(15000)
if (-not $game.HasExited) { $game.Kill() }
PS
powershell -NoProfile -ExecutionPolicy Bypass -File out/e2e.ps1
cat out/e2e/logs/* | tail -30
find out/e2e -type f | head -30
rm -rf out/app out/e2e.ps1
