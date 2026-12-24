set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head; WSR_EVENINGS=14000 WSR_FIRST=1 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter FullyQualifiedName~TalkEvening --logger 'console;verbosity=normal' 2>&1 | grep -vE 'xUnit.net|^\s*$' | head -230
