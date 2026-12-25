set -o pipefail
mkdir -p out
export REPORT=$PWD/out/fuzz.txt
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300
for seed in 1 2 3 4; do SEED=$seed SECONDS_EACH=45 bash -c 'export SEED; SECONDS=150; export SECONDS; REPORT=$REPORT timeout 900 dotnet test tests/Wsr.Core.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build --filter "FullyQualifiedName~Our_own_recordings|FullyQualifiedName~Settings_that|FullyQualifiedName~The_web_server" > out/t$SEED.txt 2>&1' & done; wait
grep -h -E "\[FAIL\]|^Total|Passed:|Failed:|Error Message" -A6 out/t*.txt | cut -c1-300 | head -60
cut -c1-420 out/fuzz.txt | head -200
