set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -3
run() { dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=normal' --filter "$1" 2>&1 | grep -aE "^\s+Failed |Total tests|  Passed:|Total time" | tr '\n' ' '; echo; }
echo "== six classes together with the scout prices, 15 times"; for i in $(seq 15); do run 'FullyQualifiedName~One_to_six|FullyQualifiedName~An_invented_class|FullyQualifiedName~ScoutPriceTests'; done
echo "== everything, 6 times"; for i in 1 2 3 4 5 6; do run 'FullyQualifiedName!~NoSuchTest'; done
