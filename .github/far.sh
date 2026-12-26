set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build; WSR_ORDERS=60 WSR_CLAUSES=15000 dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build
