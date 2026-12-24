set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=minimal" --filter "FullyQualifiedName~Edges" 2>&1 | grep -vE "Passed Wsr" | head -60; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | head; ls -la out/app; out/app/wesimracers.exe --check out/check https://github.com & wait; cat out/check/check.txt; rm -f out/app/*.pdb
