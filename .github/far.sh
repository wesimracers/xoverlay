set -o pipefail
mkdir -p out
export WSR_EVENINGS=250; dotnet test tests/Wsr.Engineer.Tests -p:RunAnalyzers=false --nologo --filter "FullyQualifiedName~GarageLeadTests.Whatever|FullyQualifiedName~GarageEveningTests.Whatever" --logger "console;verbosity=normal" 2>&1 | grep -vE "\[xUnit" | cut -c1-900 | tail -110
