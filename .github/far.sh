set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
P=tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64/Wsr.Pretender.exe
powershell -NoProfile -ExecutionPolicy Bypass -File tools/look-at-game.ps1 -Game iracing -Seconds 5 -Name nothing
$P iracing at=600 minutes=1 window=no & sleep 4; powershell -NoProfile -ExecutionPolicy Bypass -File tools/look-at-game.ps1 -Game iracing -Seconds 35 -Name live; wait
$P iracing replay=yes at=600 minutes=1 window=no & sleep 4; powershell -NoProfile -ExecutionPolicy Bypass -File tools/look-at-game.ps1 -Game iracing -Seconds 35 -Name replay; wait
$P lmu at=600 minutes=1 window=no & sleep 4; powershell -NoProfile -ExecutionPolicy Bypass -File tools/look-at-game.ps1 -Game lmu -Seconds 35 -Name practice; wait
ls -la tools/result; cp -r tools/result out/look
