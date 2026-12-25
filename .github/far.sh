set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sed "s/ \[.*//" | sort -u; for i in 1 2 3 4 5 6; do echo "== $i"; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" > /tmp/core$i.txt 2>&1 & dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" > /tmp/eng$i.txt 2>&1; wait; grep -h -E -A9 "Error Message|^Total tests|^     (Passed|Failed):|^  Failed Wsr" /tmp/core$i.txt /tmp/eng$i.txt | grep -v "^--$" | head -60; done
