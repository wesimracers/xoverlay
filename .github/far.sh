set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; WSR_EVENINGS=3000 WSR_EVENING=$((CASE * 5000)) WSR_FIRST=$((CASE * 10000)) WSR_HOURS=24 WSR_REAL_SECONDS=600 timeout 6500 dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~Evening|FullyQualifiedName~TalkRadio|FullyQualifiedName~TalkReal|FullyQualifiedName~Fuzz"
