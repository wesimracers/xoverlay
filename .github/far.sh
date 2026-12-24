set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -60; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --filter "FullyQualifiedName~Target|FullyQualifiedName~Blap|FullyQualifiedName~DayOne|FullyQualifiedName~LmuRecording" 2>&1 | tail -40
