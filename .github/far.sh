set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
if echo 'none:0:off,none:0:open,iracing:64:off,iracing:64:all-open,iracing:64:all-cpulimit,iracing:64:all-memlimit,lmu:64:all-long' | grep -q pads; then
  dotnet publish tools/Pad -c Release -o pad -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
  powershell -Command "Invoke-WebRequest 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe' -OutFile vigem.exe; (Start-Process ./vigem.exe -ArgumentList '/quiet','/norestart' -PassThru -Wait).ExitCode"
fi
ls -la out/app
powershell -Command 'Set-DisplayResolution -Width 1920 -Height 1080 -Force' || true
powershell -File tools/Meter/measure.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Meter meter -Out out/run -Scenes 'none:0:off,none:0:open,iracing:64:off,iracing:64:all-open,iracing:64:all-cpulimit,iracing:64:all-memlimit,lmu:64:all-long' -Settle 40 -Seconds 50 -Lines 14 -Profile ''
rm -rf out/app; find out -name '*.wsr' -delete; find out -name 'voice' -prune -exec rm -rf {} + 2>/dev/null; true

