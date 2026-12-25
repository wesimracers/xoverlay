set -o pipefail
mkdir -p out
export REPORT="$(cygpath -w $PWD/out/letters.txt)"
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E " error |rror\(s\)" | sort -u | cut -c1-300
timeout 600 dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryLetters" 2>&1 | tail -12 | cut -c1-400
cat out/letters.txt
