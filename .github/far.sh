set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5; for i in 1 2 3 4; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep "Failed W\|Total tests\|Passed: \|Failed: \|Actual" | cut -c1-300; done
