set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~EngineerServiceTests" 2>&1 | grep -E "Error Message|^  Failed|     Passed:|     Failed:| error |did not happen" -A3 | tail -40
