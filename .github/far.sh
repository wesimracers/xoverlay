set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^.xUnit\|^  Passed" | cut -c1-900 | tail -40; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "warning|error|rror\(s\)" | sort -u | head -10; out/app/wesimracers.exe --check out/check; echo "check says $?"; ls out/check | head; cat out/check/*.txt 2>/dev/null | head -40; rm -rf out/app
