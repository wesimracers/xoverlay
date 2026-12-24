set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; L="dotnet run --project tools/Wsr.Lab -c Release --no-build --"; $L tables out/s127 scale=1.2667 > /dev/null; $L tables out/s15 scale=1.5 only=busy,drying,rain,lmu,pits,start > /dev/null; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |^\s*$" | tail -40; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |^\s*$" | tail -12
