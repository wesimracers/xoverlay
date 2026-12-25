set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warn|rror\(s\)|arning\(s\)" | sort -u
for i in 1; do dotnet test tests/Wsr.App.Tests -c Release --no-build --blame-hang --blame-hang-timeout 5m --blame-hang-dump-type none --logger "console;verbosity=minimal" 2>&1 | grep -v "^\s*at " | grep -E "FAIL|Failed|Passed!|Assert|Expected|Actual|hang" | tail -14 || bad=1; done
for i in 1 2 3 4 5 6; do dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --logger "console;verbosity=minimal" 2>&1 | grep -v "^\s*at " | grep -E "FAIL|Failed|Passed!|Assert|Expected|Actual|Collection" | tail -14 || bad=1; done
[ -z "$bad" ]
