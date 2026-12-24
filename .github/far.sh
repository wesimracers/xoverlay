set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -20; for p in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$p -c Release --no-build --nologo -v q --logger "console;verbosity=normal" > out/log-$p.txt 2>&1; grep -E "^ +Failed |Passed:|Failed:|Total tests|^ +(Assert|System)" -A1 out/log-$p.txt | cut -c1-600 | head -60; done; dotnet run --project tools/Wsr.Lab -c Release --no-build -- exam > out/exam.txt 2>&1; echo "exam: $?"
