set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOneFuzz" > out.txt 2>&1; grep "FAULT\|Total\|Passed:\|Failed:\|Failed W" out.txt | grep -v "xUnit" | cut -c1-1500 | head -60 || true
