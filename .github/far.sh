set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o pub/app 2>&1 | grep -E "error|warning" | cut -c1-300 | tail -5
cat > shot.ps1 <<'PS'
Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$out = "$pwd/out"; $data = "$pwd/demo-data"
# Once to get the settings file, then with every table on and the driver names in the standings.
$p = Start-Process "$pwd/pub/app/wesimracers.exe" -ArgumentList '--demo', '--data', $data -PassThru
Start-Sleep 8; Stop-Process -Id $p.Id; Start-Sleep 2
python -c "
import json
p=r'demo-data/settings.json'; s=json.load(open(p,encoding='utf-8-sig')); o=s['overlays']
print({k:v['on'] for k,v in o.items()})
for k in ('sectors','tyres'): o[k]['on']=True
o['standings'].setdefault('columns',[]); print(o['standings']['columns'][:2])
json.dump(s,open(p,'w',encoding='utf-8'))
"
$p = Start-Process "$pwd/pub/app/wesimracers.exe" -ArgumentList '--demo', '--data', $data -PassThru
foreach ($wait in 20, 170) {
  Start-Sleep $wait
  $size = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
  $picture = New-Object System.Drawing.Bitmap $size.Width, $size.Height
  $canvas = [System.Drawing.Graphics]::FromImage($picture)
  $canvas.CopyFromScreen(0, 0, 0, 0, $size)
  $picture.Save("$out/demo-$wait.png")
  "$wait s: $($size.Width) x $($size.Height), running: $(-not $p.HasExited), cpu $($p.TotalProcessorTime.TotalSeconds) s, memory $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB"
  $p.Refresh()
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id }
Get-Content "$data/wesimracers.log" -ErrorAction SilentlyContinue | Select-Object -Last 25
PS
powershell -ExecutionPolicy Bypass -File shot.ps1
