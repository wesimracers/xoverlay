set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sed "s/ \[.*//" | sort -u; for p in App Core Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build; done; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u; stat -c "%s bytes %n" out/app/wesimracers.exe; out/app/wesimracers.exe --check out/check; cat out/check/check.txt; rm -rf out/app
