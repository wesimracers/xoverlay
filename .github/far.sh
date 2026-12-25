set -o pipefail
mkdir -p out

powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" > /dev/null || true
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -20
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=minimal"

