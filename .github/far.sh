set -o pipefail
mkdir -p out
export REPORT=$PWD/out/nonsense PARTS=4
dotnet build tests/Wsr.Engineer.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300
for part in 0 1 2 3; do PART=$part timeout 1500 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryFacts" > out/t$part.txt 2>&1 & done; wait; true
for f in out/t*.txt; do tail -n 4 $f; done | cut -c1-300
cat out/nonsensefacts* | cut -c1-600
