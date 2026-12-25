set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
code=0
for p in Core Engineer App; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |VSTEST_ARTIFACTS" | tail -60 || code=1; done
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head -20
out/app/wesimracers.exe --check out/check || code=1; cat out/check/*.txt 2>/dev/null | head -60
ls -la out/app | head -12; rm -rf out/app
exit $code
