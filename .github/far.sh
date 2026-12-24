set -o pipefail
mkdir -p out
mkdir -p out; dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -20; for p in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$p -c Release --no-build --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -E "^ +Failed |Passed:|Failed:|Total tests|^ +(Assert|System)" -A1 | cut -c1-500 | head -40; done
