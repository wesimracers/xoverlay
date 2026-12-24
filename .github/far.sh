set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; dotnet build tools/Wsr.Strangers -c Release -v q --nologo 2>&1 | grep -E " error " | sort -u; dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~RaceNightTests|FullyQualifiedName~QuietRaceTests|FullyQualifiedName~InputTests"
