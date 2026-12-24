set -o pipefail
mkdir -p out
mkdir -p out; dotnet publish tools/Wsr.Lab -c Release -p:RunAnalyzers=false -o out/lab --nologo -v q 2>&1 | grep -E "error|warn" | head; du -sh out/lab
