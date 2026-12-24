set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; for p in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$p -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |^$" | tail -30; done
