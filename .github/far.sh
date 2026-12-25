set -o pipefail
mkdir -p out
export REPORT=$PWD/out/fuzz.txt
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
for seed in 1 2 3 4; do SEED=$seed ROUNDS=600 timeout 400 dotnet test tests/Wsr.Core.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build --filter "FullyQualifiedName~TemporaryFuzz" > out/t$seed.txt 2>&1 & done; wait
grep -h -A12 "Error Message" out/t*.txt | cut -c1-300 | head -40; ls out; sort out/fuzz.txt | uniq -c | sort -rn | cut -c1-400 | head -60
