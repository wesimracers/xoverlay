set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit\|  Passed " | cut -c1-900 | tail -70
