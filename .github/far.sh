set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --logger "console;verbosity=normal" --filter "FullyQualifiedName~Director" 2>&1 | grep -E "Passed W|Failed W|Total time|Total tests|Passed:" > out/times.txt
grep -E "\[[0-9.]+ s\]|\[[0-9]+ m" out/times.txt | sed -E 's/.*Tests\.(Director[A-Za-z]*)\.(.*) \[(.*)\]/\3 \1 \2/' | sort -t' ' -k1,1nr | head -40; grep -c "ms\]" out/times.txt; grep Total out/times.txt
