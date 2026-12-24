set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head; for i in $(seq 1 14); do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$|   at " | cut -c1-400 | head -12; done; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$|   at " | cut -c1-300 | head -20
