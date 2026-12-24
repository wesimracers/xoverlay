set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName~DayOnePage|FullyQualifiedName~ReviewPage|FullyQualifiedName~SmallPages' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -150
