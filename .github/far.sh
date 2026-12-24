set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~DayOne" 2>&1 | grep -v "^.xUnit" | cut -c1-600 | tail -30
