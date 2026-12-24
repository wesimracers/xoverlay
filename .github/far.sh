set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneLetters 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | cut -c1-900 | tail -60
