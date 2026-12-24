set -o pipefail
mkdir -p out
EVENINGS=200,127,9,15,170,107,66,77,88,99,110,121,132 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneFuzz 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | cut -c1-1500 | tail -90
