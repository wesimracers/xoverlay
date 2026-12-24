set -o pipefail
mkdir -p out
dotnet build src/Wsr.Core -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40
