set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head
cat > out/e2e.ps1 <<'PS'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n); [DllImport("user32")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b); [DllImport("user32")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags); }'
function Shot($name) { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $p = New-Object System.Drawing.Bitmap $b.Width, $b.Height; [System.Drawing.Graphics]::FromImage($p).CopyFromScreen(0, 0, 0, 0, $p.Size); $p.Save("$name.png") }
function Click($w, $x, $y) { $at = [IntPtr](($y -shl 16) -bor $x); foreach ($m in 0x200, 0x201, 0x202) { [void][W]::PostMessage($w, $m, [IntPtr]([int]($m -eq 0x201)), $at); Start-Sleep -Milliseconds 150 } }
$bin = 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64'
Copy-Item "$bin/Wsr.Pretender.exe" "$bin/Le Mans Ultimate.exe" -Force
foreach ($part in @(@('calm', 'at=900', 'speed=1', 150), @('end', 'at=3000', 'speed=4', 200))) {
    $name, $at, $speed, $seconds = $part
    $out = Join-Path (Get-Location) "out/lmu-$name"; New-Item -ItemType Directory -Force $out | Out-Null
    @{ general = @{ firstRunDone = $true } } | ConvertTo-Json | Set-Content -Encoding ascii "$out/settings.json"
    $game = Start-Process "$bin/Le Mans Ultimate.exe" -ArgumentList 'lmu','scene=dry',$at,$speed,'minutes=8','window=no' -PassThru
    Start-Sleep 4
    $app = Start-Process out/app/wesimracers.exe -ArgumentList '--data', $out -PassThru
    Start-Sleep 10
    $w = [W]::FindWindow('wesimracers.window', [NullString]::Value)
    [void][W]::SetWindowPos($w, [IntPtr](-1), 0, 0, 1024, 740, 0x40)
    Click $w 100 170; Start-Sleep 2; Shot "$out/before"
    Start-Sleep $seconds
    Click $w 100 210; Start-Sleep 2; Shot "$out/after"
    $app.Refresh(); "$name app: processor $($app.TotalProcessorTime.TotalSeconds) s, private memory $([math]::Round($app.PrivateMemorySize64 / 1MB)) MB"
    [void][W]::PostMessage([W]::FindWindow('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero)
    [void]$app.WaitForExit(15000)
    if (-not $game.HasExited) { $game.Kill(); [void]$game.WaitForExit(5000) }
    Start-Sleep 2
}
PS
powershell -NoProfile -ExecutionPolicy Bypass -File out/e2e.ps1
cat out/lmu-*/logs/* | tail -30
rm -rf out/app out/e2e.ps1 out/lmu-*/recordings out/lmu-*/knowledge
