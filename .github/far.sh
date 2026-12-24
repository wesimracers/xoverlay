set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~Views|FullyQualifiedName~Overlays_look|FullyQualifiedName~Web|FullyQualifiedName~Pages|FullyQualifiedName~Chat" 2>&1 | grep -vE "^\s+at (Xunit|System|Microsoft)|^$|^ *Stack Trace" | grep -vE "^  Passed " | cut -c1-1500 | head -220
