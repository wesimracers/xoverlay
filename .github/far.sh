set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
powershell -ExecutionPolicy Bypass -File tools/zplan-window.ps1 -App out/app/wesimracers.exe -Out out/window
r=$?
rm -rf out/app
exit $r
