set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -30; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -40; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | head; out/app/wesimracers.exe --check out/check; cat out/check/check.txt; ls -la out/app/wesimracers.exe; rm -rf out/app
