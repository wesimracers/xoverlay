set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOneFuzz|FullyQualifiedName~LapsPit|FullyQualifiedName~DayOneComeback" > out.txt 2>&1; grep -v "^.xUnit\|^  Passed\|^   at \|^     at " out.txt | cut -c1-400 | head -150 || true
