set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; WSR_NIGHTS=800 WSR_NIGHT=$((100000 + CASE * 1000)) timeout 7000 dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~RaceNight"
