set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages only=before size=1180x1200,860x1200
