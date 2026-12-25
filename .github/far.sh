set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build; a=$?
mkdir -p out/pages; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll pages out/pages only=overlays | tail -3
exit $a
