set -o pipefail
mkdir -p out

powershell -Command "(Get-ItemProperty \"HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0\").\"~MHz\"; (Get-CimInstance Win32_OperatingSystem).BuildNumber"
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head
for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Lightness" 2>&1 | grep -E "Passed!|Failed|Error Message|Range|Actual|\[FAIL" | head -12; done
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5
powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" > /dev/null || true
powershell -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games > out/games.txt 2>&1; echo "beside the games $?"
cat out/games/cost.txt; grep -a "costs per second" out/games.txt | cut -c1-140
rm -rf out/app; find out -name "*.wsr" -delete; true

