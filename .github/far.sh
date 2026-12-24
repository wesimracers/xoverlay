set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q -p:RunAnalyzers=false 2>&1 | grep -E "error" | sort -u | head
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after sizes=860x560,1180x820,1600x1000 scales=1
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after sizes=1180x820 scales=1.5
dotnet out/lab/Wsr.Lab.dll bill demo:busy picture=out/pages/shared.png
dotnet out/lab/Wsr.Lab.dll bill demo:lmu me=101 picture=out/pages/shared-lmu.png
ls out/pages | wc -l
