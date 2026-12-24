set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u
for i in 0 1 2 3; do (WSR_FIRST=$((760001 + i * 1500)) WSR_EVENINGS=1500 timeout 800 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --logger 'console;verbosity=normal' --filter FullyQualifiedName~TalkEveningTests > out/ev$i.txt 2>&1; tail -150 out/ev$i.txt | grep -v '^\s*$' | cut -c1-300) & done; wait
