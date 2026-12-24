set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q --nologo 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -25
dotnet publish src/Wsr.App -c Release -o out/app -v q --nologo 2>&1 | grep -E "error|warning" | sort -u
ls -la out/app | tail -3
out/app/wesimracers.exe --check out/check; echo "check ended with $?"
tail -5 out/check/check.txt
powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games 2>&1 | tail -40
rm -rf out/app
