set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
powershell -Command 'Set-DisplayResolution -Width 1920 -Height 1080 -Force' || true
powershell -File tools/Meter/demo.ps1 -App out/app/wesimracers.exe -Meter meter -Out out/run
rm -rf out/app; find out -name *.wsr -delete; true

