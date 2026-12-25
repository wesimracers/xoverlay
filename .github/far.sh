set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+at |^\s+Passed " | tail -90; dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head; ls -la out/app | head; out/app/wesimracers.exe --check out/check; echo "check ended with $?"; cat out/check/check.txt; rm -rf out/app
