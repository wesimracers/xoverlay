set -o pipefail
mkdir -p out
T=tests/Wsr.Engineer.Tests; F="FullyQualifiedName~What_is_said_while_the_line_is_being_built"
dotnet build $T -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5
burn() { while :; do :; done; }
for i in 1 2 3 4 5 6 7 8; do burn & pids="$pids $!"; done
count() { bad=0; for i in $(seq 1 25); do dotnet test $T -c Release --nologo --no-build --filter "$F" 2>&1 | grep -q "Passed!" || bad=$((bad+1)); done; echo "$1: $bad of 25 rounds failed"; }
count new
sed -i "s/await FakeLine.Soon(() => _line.Seconds >= Math.Min(seconds.*$/await FakeLine.Soon(() => _line.Seconds > before);/" $T/OpenAiLiveTests.cs
grep -c "_line.Seconds > before);" $T/OpenAiLiveTests.cs
dotnet build $T -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5
count old
kill $pids; true
