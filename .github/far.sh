set -o pipefail
mkdir -p out
EVENINGS=601-1200 dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter 'FullyQualifiedName~DayOneSearch' 2>&1 | grep 'bad, \|BAD\|error' | cut -c1-300 | head -60
dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo -v m --filter 'FullyQualifiedName!~DayOneSearch' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -40
