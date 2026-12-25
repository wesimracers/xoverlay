set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
powershell -Command 'Set-DisplayResolution -Width 1920 -Height 1080 -Force' || true
powershell -File tools/Meter/year.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Meter meter -Out out/run -Pattern tools/YearPattern
rm -rf out/app out/run/year/history out/run/year/knowledge; find out -name *.wsr -delete; true

