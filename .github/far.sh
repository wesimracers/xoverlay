set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -60; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | tail -60; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -100; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | tail -80; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u | head; out/app/wesimracers.exe --check out/check; echo check $?; rm -rf out/app
