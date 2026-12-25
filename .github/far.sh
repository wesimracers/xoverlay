set -o pipefail
mkdir -p out
export REPORT="$(cygpath -w $PWD/out/report.txt)"
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E " error |rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryAttack" 2>&1 | tail -3
cat out/report.txt
