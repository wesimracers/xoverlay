set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*at \|\[PASS\]\|^  Passed" | tail -30
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
out/app/wesimracers.exe --check out/check; grep -v "^OK" out/check/check.txt | head -20; grep -c "^OK" out/check/check.txt
