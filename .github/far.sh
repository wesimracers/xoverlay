set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~Review" 2>&1 | grep -v "^\s*at \|\[PASS\]" | grep -v "^  Passed.*\[<\|^  Passed.*\[[0-9]* ms" | tail -120
