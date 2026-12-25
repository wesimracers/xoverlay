set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
powershell -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games > out/beside.txt 2>&1; echo "the script ended with $?"
grep -v "costs per second" out/beside.txt | cut -c1-260 | tail -45
find out/games -path '*debug*' -type f | xargs ls -l | awk '{print $5, $9}'
rm -rf out/app out/games
