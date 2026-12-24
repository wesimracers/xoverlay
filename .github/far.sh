set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build; WSR_EVENINGS=700 WSR_EVENING=1000 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Whatever_he_says"; WSR_EVENINGS=300 WSR_EVENING=1000 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Whatever_a_driver"
