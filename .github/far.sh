set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -20
dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Review|FullyQualifiedName~Memory|FullyQualifiedName~SmallPages|FullyQualifiedName~Pages" --logger "console;verbosity=normal" 2>&1 | grep -E "error CS|^  Failed|Total tests|     Passed|     Failed|cut off" | cut -c1-260 | sort -u
dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll pages out/pages only=before,after,races,home size=860x560,1180x820
