set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E " error |Error" | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E " error |Error" | sort -u | head
pwsh -NoProfile -c "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
powershell -NoProfile -ExecutionPolicy Bypass -Command "./tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; exit \$LASTEXITCODE" 2>&1 | grep -E "PROBLEM|% of the whole|error|disturb|quiet| warn" | cut -c1-330 | tail -50
exit ${PIPESTATUS[0]}
