set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; for i in 1 2 3 4 5 6; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" | grep -v "Passed Wsr" | grep -v "^$" | head -24; done; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build
