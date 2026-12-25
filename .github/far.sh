set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -m:4 -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~A_file_that_he_has_open" --logger "console;verbosity=normal" 2>&1 | grep -vE "^\[xUnit" | cut -c1-500 | tail -20
