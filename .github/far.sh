set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
r=0
for t in Core Engineer App; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build || r=1; done
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
out/app/wesimracers.exe --check out/check || r=1
cat out/check/*.txt 2>/dev/null | head -40
rm -rf out/app
exit $r
