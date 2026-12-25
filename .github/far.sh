set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warn|rror\(s\)|arning\(s\)" | sort -u
for part in App Core Engineer; do dotnet test "tests/Wsr.$part.Tests" -c Release --no-build --blame-hang --blame-hang-timeout 5m --blame-hang-dump-type none --logger "console;verbosity=minimal" 2>&1 | grep -v "^\s*at " | tail -60 || bad=1; done
[ -z "$bad" ]
