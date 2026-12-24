set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build -v q 2>&1 | tail -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | tail -40; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -20; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u; out/app/wesimracers.exe --check out/check; tail -30 out/check/check.txt; rm -rf out/app
