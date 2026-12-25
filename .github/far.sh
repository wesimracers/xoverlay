set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -p:RunAnalyzers=false --nologo -v q 2>&1 | grep -E "rror\(s\)|error" | sort -u; for i in 1 2 3; do cat /proc/uptime; dotnet test tests/Wsr.App.Tests --no-build --nologo --filter "FullyQualifiedName~EngineerServiceTests" --logger "console;verbosity=normal" 2>&1 | grep -A3 "Failed \|Passed: \|Failed: " | cut -c1-600; done
