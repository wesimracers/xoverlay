set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s*at |^\s*$|xUnit.net|^\s*Passed " | cut -c1-700
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-400
out/app/wesimracers.exe --check out/check; echo "check: $?"
cat out/check/*.txt 2>/dev/null | head -60; ls -la out/app/*.exe; rm -rf out/app
