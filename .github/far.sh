set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -vE "^  Passed|Discover|Starting" | tail -60
