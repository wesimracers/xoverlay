set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -p:RunAnalyzers=false --nologo -v q 2>&1 | grep -E "rror\(s\)|error" | sort -u; cat /proc/uptime; (dotnet test tests/Wsr.App.Tests --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -A4 "Failed .*garage_the_buttons\|Passed .*garage_the_buttons") ; for i in 1 2 3 4; do cat /proc/uptime; dotnet test tests/Wsr.App.Tests --no-build --nologo --filter "FullyQualifiedName~EngineerServiceTests.In_the_garage" --logger "console;verbosity=normal" 2>&1 | grep -A3 "Failed \|Passed " | cut -c1-600; done
