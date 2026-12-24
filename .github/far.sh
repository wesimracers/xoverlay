set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Target|FullyQualifiedName~Cue|FullyQualifiedName~Blap|FullyQualifiedName~Web|FullyQualifiedName~Shop"
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
pwsh -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
out/app/wesimracers.exe --check out/check; cat out/check/check.txt 2>/dev/null | tr -d "\000" | head -40
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
pwsh -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; echo "evening ended with $?"
rm -rf out/app
