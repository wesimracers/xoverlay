set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Scout|FullyQualifiedName~DemoPlant" --logger "console;verbosity=normal" 2>&1 | grep -E "Passed Wsr|Failed|Passed!|Total" | sed -E "s/Wsr.Core.Tests.//" | awk "{print}" | sort -t"[" -k2 | tail -80
