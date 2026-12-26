set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release -p:RunAnalyzers=false --nologo -v q --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at |^  Passed|^\[xUnit' | tail -90
