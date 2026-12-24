set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head
for i in 0 1 2 3; do ( first=$(( 500001 + i * 5000 )); WSR_PROGRESS=$PWD/out/progress-$i.txt WSR_EVENINGS=5000 WSR_FIRST=$first timeout 1000 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter FullyQualifiedName~TalkEvening --logger 'console;verbosity=normal' > out/run-$i.txt 2>&1; echo "process $i: $? at $(cat out/progress-$i.txt)" ) & done; wait
grep -hE '^ *evening|heard|line' out/run-*.txt | grep -E '^ *evening' | cut -c1-250 | head -30; true
