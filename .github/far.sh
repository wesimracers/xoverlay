set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter FullyQualifiedName~ReviewAttack --logger "console;verbosity=detailed" > out/attack.txt 2>&1
grep -v "^\s*at System\|^\s*at Xunit\|^   at Invoke" out/attack.txt | tail -60 | cut -c1-400
