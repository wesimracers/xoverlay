set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q 2>&1 | grep -vE "^\s+at " | tail -25; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|IL[0-9]{4}" | sort -u | head; ls -la out/app/wesimracers.exe; mkdir -p out/check; timeout 90 out/app/wesimracers.exe --check "$(cygpath -w $PWD/out/check)"; echo "ended $?"; cat out/check/check.txt; rm -rf out/app
