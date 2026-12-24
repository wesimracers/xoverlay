set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName!~DayOneSearch' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -60
EVENINGS=1201-1800 dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'bad, \|BAD\|error' | cut -c1-300 | head -60
