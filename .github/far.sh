set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; for s in IRacing LeMansUltimate RFactor2; do ZZ_MINUTES=4 ZZ_SEED=$((CASE * 100000)) dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo --logger "console;verbosity=detailed" --filter "FullyQualifiedName~ZzBrokenFiles&DisplayName~$s" > out/$s.txt 2>&1 & done; wait; tail -n +1 out/*.txt | cut -c1-900 | grep -v "^$" | head -400
