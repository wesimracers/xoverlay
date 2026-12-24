set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; L="dotnet run --project tools/Wsr.Lab -c Release --no-build --"; $L tables out/s127 scale=1.2667 > /dev/null; $L tables out/s1 scale=1 only=busy,pits,late,told,lmu-told,garage > /dev/null; $L tables out/s2 scale=2 only=busy,pits,late,told,lmu-told > /dev/null; $L tables costs
