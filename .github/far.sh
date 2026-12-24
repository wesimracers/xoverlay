set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=minimal" --filter "FullyQualifiedName~Edges" 2>&1 | grep -vE "Passed Wsr" | head -60; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | head; out/app/wesimracers.exe --check out/check & wait; grep -i screen out/check/check.txt; cat out/trace.txt; rm -rf out/app
