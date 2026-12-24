set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; export WSR_NIGHTS=400 WSR_NIGHT=${CASE}000; dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~RaceNightGameTests"
