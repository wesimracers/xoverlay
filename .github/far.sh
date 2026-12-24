set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|Elapsed" | sort -u | head -10; for p in Wsr.Engineer.Tests Wsr.App.Tests; do dotnet test tests/$p -c Release --no-build --nologo -v q --logger "console;verbosity=normal" > out/log-$p.txt 2>&1; grep -E "^ +Failed |Passed:|Failed:|Total tests|^ +(Assert|System)" -A1 out/log-$p.txt | cut -c1-500 | head -40; done
