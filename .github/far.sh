set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|rror\(s\)" | sort -u | tail -5; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; ls tools/Wsr.Pretender/bin/Release; powershell -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game $(dirname $(find tools/Wsr.Pretender/bin/Release -name Wsr.Pretender.exe | head -1)) -Out out/games 2>&1 | grep -E "processor|PROBLEM|error" | head -30; rm -rf out/app; ls -la out/games
