set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | head; powershell -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; ls out/games out/games/*; rm -rf out/app
