set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build; WSR_EVENINGS=400 WSR_EVENING=400 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Whatever_he_says_and" 2>&1 | grep -vE "^\s+at |^$" | tail -100
