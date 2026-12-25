set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -60; WSR_ORDERS=150 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Whatever_he_says_and_presses" 2>&1 | tail -90
