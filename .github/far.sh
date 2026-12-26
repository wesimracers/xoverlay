set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E 'error|warning|rror\(s\)|arning\(s\)' | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --no-build --nologo -v q --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at |^  Passed|^\[xUnit' | tail -90; dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo -v q --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at |^  Passed|^\[xUnit' | tail -90
