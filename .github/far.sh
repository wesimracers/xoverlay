set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u
IFS=- read sim first seconds nights <<< "$CASE"
ZZ_NIGHT=$first ZZ_SECONDS=$seconds ZZ_NIGHTS=$nights dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~ZzTwins&DisplayName~$sim" 2>&1 | tail -30
cp /tmp/out/* out/ ; ls -la out; true
