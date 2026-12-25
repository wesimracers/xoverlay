set -o pipefail
mkdir -p out

dotnet publish src/Wsr.App -c Release -o app-new -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
git apply -R --whitespace=nowarn mine.patch && dotnet publish src/Wsr.App -c Release -o app-old -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|warning' | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
dotnet publish tools/Meter -c Release -o meter -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -5
ls -la app-new/*.exe app-old/*.exe
powershell -Command 'Set-DisplayResolution -Width 1920 -Height 1080 -Force' || true
powershell -File tools/Meter/beside.ps1 -Old app-old/wesimracers.exe -New app-new/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Meter meter -Out out/run -Kind iracing -Cars 64 -Seconds 20
find out -name '*.wsr' -delete; true

