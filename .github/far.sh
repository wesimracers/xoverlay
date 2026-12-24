set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; timeout 420 dotnet test tests/Wsr.Core.Tests -c Release --nologo -v n --no-build --blame-hang --blame-hang-timeout 60s --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*$\|  Passed " | cut -c1-300 | tail -90
