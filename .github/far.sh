set -o pipefail
mkdir -p out
export REPORT=$PWD/out/slow.txt
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300
for seed in 1 2 3; do SEED=$seed timeout 900 dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporarySlow2" > out/t$seed.txt 2>&1 & done; wait; true
for f in out/t*.txt; do tail -n 3 $f; done | cut -c1-300
cut -c1-3500 out/slow.txt
