set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u; dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error" | sort -u; powershell -NoProfile -ExecutionPolicy Bypass -File tools/_try.ps1; rm -rf out/app
