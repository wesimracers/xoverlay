set -o pipefail
mkdir -p out
export WSR_EVENINGS=120; timeout 1300 dotnet test tests/Wsr.Engineer.Tests -p:RunAnalyzers=false --nologo --filter "FullyQualifiedName~GarageLeadTests.Whatever" --logger "console;verbosity=normal" 2>&1 | grep -vE "\[xUnit" | cut -c1-900 | tail -110
