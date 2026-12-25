set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
ls -la out/app
powershell -Command 'Set-DisplayResolution -Width 1920 -Height 1080 -Force' || true
powershell -File tools/Meter/measure.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Meter meter -Out out/run -Scenes 'none:0:open,none:0:off,none:0:all,iracing:64:off,iracing:64:all-open,iracing:64:all-open-move' -Settle 30 -Seconds 40 -Profile 'wsr-ui,main,window'
rm -rf out/app; find out -name '*.wsr' -delete; find out -name 'voice' -prune -exec rm -rf {} + 2>/dev/null; true

