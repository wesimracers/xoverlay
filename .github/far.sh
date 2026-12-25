set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=normal' 2>&1 | grep -vE "^\s+Passed |^\s*$|\[xUnit|Starting:|Discover|Finished:" | cut -c1-900 | head -220; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=normal' 2>&1 | grep -vE "^\s+Passed |^\s*$|\[xUnit|Starting:|Discover|Finished:" | cut -c1-900 | head -220
