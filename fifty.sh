F=tests/Wsr.Core.Tests/ChatDeskTests.cs
try() { dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E 'error' | sort -u; for i in $(seq 1 12); do yes > /dev/null & done; for i in $(seq 1 25); do dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo -v m --filter 'FullyQualifiedName~Fifty_times_off_and_on' 2>&1 | grep 'Passed!\|Failed!' | sed -E 's/, Passed.*Duration/ Duration/' | cut -c1-90; done | sort | uniq -c; kill $(jobs -p); wait 2>/dev/null; }
echo STEP 0.2; try
sed -i 's/ChatPlatform.YouTube)?.Health == Health.Good, step: 0.2);/ChatPlatform.YouTube)?.Health == Health.Good, step: 0.05);/' $F; git diff --stat 2>/dev/null
echo STEP 0.05; try
