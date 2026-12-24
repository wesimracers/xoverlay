set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; L="dotnet run --project tools/Wsr.Lab -c Release --no-build --"; $L bill demo:busy picture=out/bill1.png | head -3; $L bill demo:drying me=31 other=24 picture=out/bill2.png | head -3; $L pages out/pages only=after,before size=860x560,1180x820; $L pages out/pages only=after-more,after-out,after-won,before-trouble size=1000x1300 scale=1.25
