set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^.xUnit\|^  Passed" | cut -c1-900 | tail -40; done
