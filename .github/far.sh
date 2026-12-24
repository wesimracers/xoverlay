set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -20; for p in Core Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$" | cut -c1-260 | head -120; done
