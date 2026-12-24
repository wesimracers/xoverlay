set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | tail -15; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | tail -8; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages size=860x560,1180x820 scale=1 2>&1 | tail -3
