set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~Review|FullyQualifiedName~Memory" 2>&1 | grep -v "^\s*at \|\[PASS\]" | grep -v "^  Passed" | tail -60; dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q 2>&1 | grep -E "error|warning" | head; dotnet out/lab/Wsr.Lab.dll bill demo:busy | tail -4
