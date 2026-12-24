set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -20; dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -E "^ +Failed |Passed:|Failed:|^ +(Assert|System)" -A2 | cut -c1-300 | head -60
