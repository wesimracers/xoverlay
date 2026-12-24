set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --filter "FullyQualifiedName~OverlayHostTests" --logger "console;verbosity=normal" 2>&1 | grep -avE "^\s*$|\[xUnit.net|Results File" | cut -c1-300 | tail -20
