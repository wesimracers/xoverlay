set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30
for p in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$p -c Release --nologo --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "^\s*$|MethodBaseInvoker" | cut -c1-500 | tail -40; done; true
