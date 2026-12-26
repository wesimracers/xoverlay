set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u; dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at |^  Passed|^\[xUnit' | tail -90
