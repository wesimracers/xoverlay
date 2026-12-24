set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=minimal" --filter "FullyQualifiedName~EdgesWeb" 2>&1 | grep -vE "Passed Wsr" | head -60
