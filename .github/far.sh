set -o pipefail
mkdir -p out
export REPORT=$PWD/out/fuzz.txt
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
for seed in 1 2 3 4; do SEED=$seed ROUNDS=600 timeout 400 dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryFuzz" > out/t$seed.txt 2>&1 & done; wait
tail -5 out/t1.txt; sort out/fuzz.txt | uniq -c | sort -rn | cut -c1-400 | head -60
