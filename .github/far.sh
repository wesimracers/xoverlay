set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -vE "^  Passed|Discover|Starting|xUnit.net" | tail -230; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -30; mkdir -p out/p; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/p size=1180x820,860x560
