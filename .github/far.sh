set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName~DayOneLearning|FullyQualifiedName~DayOnePage|FullyQualifiedName~CarsTests' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -60
echo WITHOUT
sed -i 's/"lap-wet", "pace", BestLap/"lap-wet", BestLap/' src/Wsr.Core/Knowledge/LearningDrive.cs; git diff --stat 2>/dev/null
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter 'FullyQualifiedName~DayOneLearning' 2>&1 | grep -v '^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit' | tail -40
