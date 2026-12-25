set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~In_the_garage_the_buttons_for_tests" 2>&1 | grep -E "Error Message|^  Failed|     Passed:|     Failed:| error |did not happen" -A3 | tail -40
