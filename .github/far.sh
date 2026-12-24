set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q -p:RunAnalyzers=false 2>&1 | grep -E "error" | sort -u | head
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after size=860x560,1180x820,1600x1000
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after size=1180x820 scale=1.5
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after size=1180x1900
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~Review|FullyQualifiedName~Memory|FullyQualifiedName~DemoTests" --logger "console;verbosity=normal" 2>&1 | grep -E "error CS|^  Failed|Total tests|     Passed|     Failed" | cut -c1-260 | sort -u
