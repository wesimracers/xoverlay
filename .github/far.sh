set -o pipefail
mkdir -p out
EVENINGS=151,81,36,17,108,164,111,300,126 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~DayOneFuzz 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | cut -c1-1500 | tail -90
