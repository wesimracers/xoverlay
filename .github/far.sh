set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~Shops 2>&1 | grep -vE "^\s+at " | tail -30; dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u; dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error" | sort -u; powershell -NoProfile -ExecutionPolicy Bypass -File tools/_try.ps1; rm -rf out/app
