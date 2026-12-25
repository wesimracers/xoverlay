set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "warning|error|wesimracers" | sort -u | tail -8; ls -la out/app | head; out/app/wesimracers.exe --check out/check; echo check $?; rm -rf out/app; ls out/check | head -20
