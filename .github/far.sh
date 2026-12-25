set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E 'error|warning|rror\(s\)|arning\(s\)' | sort -u | head -60; dotnet test tests/Wsr.App.Tests -c Release --no-build --logger 'console;verbosity=minimal' 2>&1 | tail -60
