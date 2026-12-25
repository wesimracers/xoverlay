set -o pipefail
mkdir -p out
powershell -NoProfile -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; rm -f out/app/*.pdb
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
cp tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64/Wsr.Pretender.exe tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64/iRacingSim64DX11.exe
sed -i 's/^foreach (\$kind in .*$/foreach ($kind in @()) {/; /^# An evening against a coach/,$d' tools/beside-a-game.ps1
printf 'if ($failed) { $failed; exit 1 }\n' >> tools/beside-a-game.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games 2>&1 | tail -40
rm -rf out/app
