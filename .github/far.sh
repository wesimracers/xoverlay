set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -3
run() { dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=normal' --filter "$1" 2>&1 | grep -aE "^\s+Failed |Total tests|  Passed:|Total time" | tr '\n' ' '; echo; }
echo "== scout prices alone, 6 times"; for i in 1 2 3 4 5 6; do run 'FullyQualifiedName~ScoutPriceTests'; done
echo "== everything but my tables, 4 times"; for i in 1 2 3 4; do run 'FullyQualifiedName!~Tables'; done
echo "== everything, 4 times"; for i in 1 2 3 4; do run 'FullyQualifiedName!~NoSuchTest'; done
