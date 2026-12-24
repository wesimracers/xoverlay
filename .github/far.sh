set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName~DayOne&FullyQualifiedName!~Fuzz|FullyQualifiedName~Laps|FullyQualifiedName~Timing|FullyQualifiedName~Memory|FullyQualifiedName~Review|FullyQualifiedName~Traffic' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -150
