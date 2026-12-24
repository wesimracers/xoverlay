set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v m 2>&1 | grep "^  Failed\|Passed!\|Failed!\|error\|Expected\|Actual" | cut -c1-300 | tail -40; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|rror\(s\)" | sort -u; out/app/wesimracers.exe --check out/check; echo "check $?"; rm -rf out/app
