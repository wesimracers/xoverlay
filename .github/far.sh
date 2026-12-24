set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -vE "^\s+at |^\s*$" | tail -30; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|->" | tail -5; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)"; powershell tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games 2>&1 | tail -40; rm -rf out/app
