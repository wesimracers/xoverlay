set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build
