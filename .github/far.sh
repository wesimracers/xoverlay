set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; for i in $(seq 1 12); do for k in 1 2 3 4 5 6; do dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~ChatDesk" > out$k.txt 2>&1 & done; wait; cat out?.txt | grep -A14 -E "^  Failed " | cut -c1-500; done; date -u
