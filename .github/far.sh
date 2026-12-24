set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o pub/app 2>&1 | grep -E "error|warning" | cut -c1-300 | tail -5
cat > shot.ps1 <<'PS'
Set-DisplayResolution -Width 1920 -Height 1080 -Force
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$out = "$pwd/out"
$p = Start-Process "$pwd/pub/app/wesimracers.exe" -ArgumentList '--demo', '--data', "$pwd/demo-data" -PassThru
foreach ($wait in 25, 70, 80) {
  Start-Sleep $wait
  $size = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
  $picture = New-Object System.Drawing.Bitmap $size.Width, $size.Height
  $canvas = [System.Drawing.Graphics]::FromImage($picture)
  $canvas.CopyFromScreen(0, 0, 0, 0, $size, [System.Drawing.CopyPixelOperation](0x00CC0020 -bor 0x40000000))
  $picture.Save("$out/demo-$wait.png")
  "$wait s: $($size.Width) x $($size.Height), running: $(-not $p.HasExited)"
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id }
Get-ChildItem "$pwd/demo-data" -Recurse -File | ForEach-Object { "$($_.Length) $($_.Name)" } | Select-Object -First 20
Get-Content "$pwd/demo-data/*.log", "$pwd/demo-data/logs/*" -ErrorAction SilentlyContinue | Select-Object -Last 25
PS
powershell -ExecutionPolicy Bypass -File shot.ps1
