set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | tail -30
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -10
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q 2>&1 | grep -E "error|warning" | sort -u | head
dotnet out/lab/Wsr.Lab.dll pages out/pages only=before,after,races sizes=860x560,1180x820,1600x1000 scales=1,1.5
du -sh out/lab out/pages; ls out/pages | wc -l
