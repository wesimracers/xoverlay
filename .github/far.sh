set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -20; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$|   at " | cut -c1-300 | head -20; dotnet run --no-build -c Release --project tools/Wsr.Lab -- pages out only=general size=1180x2400 scale=1 | tail -1
