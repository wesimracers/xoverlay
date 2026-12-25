set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build  2>&1 | grep -vE '^VSTEST|reflection|Reflection|InvokeStub|^\s*$' | cut -c1-600 | tail -160; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build  2>&1 | grep -vE '^VSTEST|reflection|Reflection|InvokeStub|^\s*$' | cut -c1-600 | tail -160
