set -o pipefail
mkdir -p out
dotnet run --project tools/Wsr.Lab -c Release -- pages out/pages only=target,setup,before-known,after size=1180x820,860x560,1600x1000 2>&1 | tail -20
