set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; WSR_EVENINGS=400 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Whatever_he_says_and" 2>&1 | grep -vE "^\s+at |^$" | tail -140
