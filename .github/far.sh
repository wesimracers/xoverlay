set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^.xUnit" | grep -v "^  Passed" | cut -c1-900 | tail -60; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOneLearning|FullyQualifiedName~IRacingFile|FullyQualifiedName~LmuRecording|FullyQualifiedName~CarsTests" 2>&1 | grep -v "^.xUnit" | cut -c1-300 | tail -70
