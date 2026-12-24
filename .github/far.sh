set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOne" 2>&1 | grep -v "^.xUnit" | cut -c1-900 | tail -60; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOne|FullyQualifiedName~Pages" 2>&1 | grep -v "^.xUnit\|^  Passed" | cut -c1-900 | tail -60
