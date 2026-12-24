set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" > out/core.txt 2>&1; grep -E "Error Message" -A8 out/core.txt | head -60; tail -5 out/core.txt; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build | tail -4
