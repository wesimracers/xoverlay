set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
for p in Core App Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Passed!|Failed!" | cut -c1-300; done
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u
out/app/wesimracers.exe --check out/check; cat out/check/check.txt | tail -40
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "rror\(s\)"
powershell -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games 2>&1 | tail -60
rm -rf out/app
