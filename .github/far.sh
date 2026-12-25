set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
powershell -File tools/Meter/measure.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Meter meter -Out out/run -Scenes start -Settle 1 -Seconds 1 -Profile ''
for i in 1 2 3; do RUNNER_TEMP="$RUNNER_TEMP/$i"; export RUNNER_TEMP; mkdir -p "$RUNNER_TEMP"; pwsh -File install-step.ps1; echo "install step $i: $?"; done
rm -rf out/app; true

