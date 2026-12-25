set -o pipefail
mkdir -p out
dotnet build --nologo -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | cut -c1-300 | tail -40; dotnet test tests/Wsr.Engineer.Tests --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+Passed |\[xUnit" | cut -c1-700 | tail -160
