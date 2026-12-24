set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Passed!|Failed!|Assert|Expected|Actual" | cut -c1-240
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warn|rror\(s\)" | sort -u | cut -c1-300
ls -l out/app/wesimracers.exe
out/app/wesimracers.exe --check out/check; echo "self-check ended with $?"
cat out/check/check.txt | cut -c1-200 | tail -60
rm -rf out/app
