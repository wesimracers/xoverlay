set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; for i in 1 2; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed |Error Message|Passed:|^Expected|^Actual|bytes|^   Assert|Total time" -A2 | cut -c1-300 | head -60; done; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |^$" | tail -8; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll views out only=strategy
