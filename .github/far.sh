set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q -p:RunAnalyzers=false 2>&1 | grep -E "error" | sort -u | head
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after,home size=860x560,1180x820
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after size=860x560 scale=1.5
