set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300; for p in Core App Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build 2>&1 | grep -aE "\[FAIL\]|Failed |Passed!|Failed!|Error Message|Assert" | cut -c1-300 | head -40; done; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|wesimracers ->" | tail -3; out/app/wesimracers.exe --check out/check; echo "check ended with $?"; cat out/check/check.txt | cut -c1-160 | head -30; rm -rf out/app
