set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Error|Warn" | sort -u | cut -c1-300 | tail -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Failed!|Passed!|error" | cut -c1-260 | sort -u
