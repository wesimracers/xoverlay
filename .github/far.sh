set -o pipefail
mkdir -p out
for h in 1 24; do WSR_HOURS=$h dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~In_a_long_race' 2>&1 | grep -vE '^\s*$'; done
