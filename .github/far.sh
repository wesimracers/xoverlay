set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head
for i in 0 1 2 3 4 5 6 7; do ( WSR_FIRST=$(( 101 + i )) WSR_REAL_SECONDS=300 timeout 700 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter FullyQualifiedName~On_a_bad_day --logger 'console;verbosity=normal' > out/run-$i.txt 2>&1; echo "seed $(( 101 + i )): $?" ) & done; wait
grep -hA12 'Error Message' out/run-*.txt | cut -c1-600 | head -80; true
