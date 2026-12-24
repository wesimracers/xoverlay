set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*at \|\[PASS\]" | grep -v "^  Passed" | tail -60
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -5
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E 'error|warning' | sort -u; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages only=after,before size=860x560,1180x820; for d in busy lmu; do dotnet run --project tools/Wsr.Lab -c Release --no-build -- bill demo:$d other=all; done
