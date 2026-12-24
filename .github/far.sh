set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head; ls -la out/app/*.exe; G=$(find tools/Wsr.Pretender/bin/Release -name Wsr.Pretender.exe | head -1); powershell -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game "$(dirname "$G")" -Out out/games 2>&1 | tail -60; rm -rf out/app; find out/games -name "*.wsr" -delete
