set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
r=0
for t in App Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build || r=1; done
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
out/app/wesimracers.exe --check out/check || r=1
grep -v "^OK" out/check/*.txt | head -20
powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" > /dev/null || true
powershell -ExecutionPolicy Bypass -File tools/zplan-two-games.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/two || r=1
rm -rf out/app
exit $r
