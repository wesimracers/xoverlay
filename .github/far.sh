set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E " error " | sort -u
powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
powershell -ExecutionPolicy Bypass -File tools/zplan-first-evening.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/first
r=$?
rm -rf out/app
exit $r
