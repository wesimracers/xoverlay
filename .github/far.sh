set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'EOF'
$App = Resolve-Path out/app/wesimracers.exe; $Game = Resolve-Path tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64
$data = "$(Resolve-Path out)/run/replay"; New-Item -ItemType Directory -Force $data | Out-Null
$on = @{}; foreach ($id in 'relative', 'standings', 'map') { $on[$id] = @{ on = $true } }
@{ general = @{ firstRunDone = $true }; limits = @{ debug = $true }; overlays = $on } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii "$data/settings.json"
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
$running = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'replay=yes', 'event=71234999', 'at=600', 'minutes=3', "log=$data/game.txt" -PassThru
Start-Sleep 5
$p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 45
Start-Process $App -ArgumentList '--close' -Wait
if (-not $p.WaitForExit(20000)) { 'it did not end'; Stop-Process $p }
$running.Kill()
Get-ChildItem -Recurse "$data/debug" | Where-Object { -not $_.PSIsContainer } | ForEach-Object { '   {0,10}  {1}' -f $_.Length, $_.FullName.Substring($data.Length) }
Get-Content "$data/debug/*/overlays.txt" | Select-Object -Last 45
"$([int](Get-Item $App).Length / 1MB) MB"
EOF
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/run
