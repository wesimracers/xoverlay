set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages only=after size=1180x1400,860x1400; dotnet run --project tools/Wsr.Lab -c Release --no-build -- bill demo:drying picture=out/bill.png
