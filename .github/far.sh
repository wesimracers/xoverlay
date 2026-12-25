set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; for i in 1 2 3 4; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+Passed |^\s*$|\[xUnit|Starting:|Discover|Finished:" | cut -c1-1200 | head -60; done; true
