set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -v "^\s*at " | tail -6; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -8; ls -la out/app/wesimracers.exe; out/app/wesimracers.exe --check out/check; echo "check: $?"; grep -v "^OK" out/check/*.txt | head; rm -rf out/app
