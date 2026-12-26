set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit\|^  Passed\|   at System\|   at Xunit" | tail -80
true
