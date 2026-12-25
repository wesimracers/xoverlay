set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -20
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "Passed!|Failed|\[FAIL\]|error" | head -40
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u | head -10
ls -la out/app/wesimracers.exe
timeout 120 out/app/wesimracers.exe --check out/check; echo "check ended with $?"; ls out/check | head; tail -25 out/check/*.txt 2>/dev/null | cut -c1-200
rm -rf out/app
