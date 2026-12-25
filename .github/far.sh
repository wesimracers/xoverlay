set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build
a=$?
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build
b=$?
exit $((a+b))
mkdir -p out/pages; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll pages out/pages only=engineer | tail -2
