set -o pipefail
mkdir -p out
export WSR_EVENINGS=300; timeout 1300 dotnet test tests/Wsr.Engineer.Tests -p:RunAnalyzers=false --nologo --filter "FullyQualifiedName~GarageLeadTests.Whatever" --logger "console;verbosity=normal" 2>&1 | grep -vE "\[xUnit|^   at " | cut -c1-500 | tail -90
