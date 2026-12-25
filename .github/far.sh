set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build  2>&1 | grep -v '^\s*at \|Stack Trace' | cut -c1-600 | head -150
