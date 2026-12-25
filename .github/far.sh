set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E " error |rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~ViewsHostTests|FullyQualifiedName~OverlayHostTests"
a=$?
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E " error " | sort -u
powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" > /dev/null || true
powershell -ExecutionPolicy Bypass -File tools/zplan-two-games.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/two
r=$?
rm -rf out/app
exit $((a+r))
