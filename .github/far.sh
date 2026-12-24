set -o pipefail
mkdir -p out
cp tests/Wsr.Core.Tests/ChatDeskTests.cs /tmp/new.cs
try() { cp $1 tests/Wsr.Core.Tests/ChatDeskTests.cs; dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u; for i in $(seq 1 12); do yes > /dev/null & done; for i in $(seq 1 12); do dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo -v m --filter 'FullyQualifiedName~Fifty_times_off_and_on|FullyQualifiedName~Silence_stops_the_voice' 2>&1 | grep '^  Failed\|Passed!\|Failed!' | cut -c1-160; done; kill $(jobs -p); wait; }
echo OLD; try old-chat.txt; echo NEW; try /tmp/new.cs
