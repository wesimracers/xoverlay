set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E " error |Error" | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E " error |Error" | sort -u | head
pwsh -NoProfile -c "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
powershell -NoProfile -ExecutionPolicy Bypass -Command "./tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; exit \$LASTEXITCODE" 2>&1 | grep -E "PROBLEM|processor|error|\| relative|\| map|[0-9]+ m:" | cut -c1-330 | tail -70
code=${PIPESTATUS[0]}
dotnet test tests/Wsr.Core.Tests -c Release --nologo --filter "FullyQualifiedName~ScriptTests|FullyQualifiedName~Shops" 2>&1 | grep -E "Error Message|^  Failed|Passed!|Failed!| error " -A7 | head -40
exit $code
