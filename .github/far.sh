set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | tail -15; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages size=860x560,1180x820,1920x1080 scale=1 2>&1 | tail -3; dotnet run --project tools/Wsr.Lab -c Release --no-build -- pages out/pages15 size=860x560,1180x820 scale=1.5 2>&1 | tail -3
