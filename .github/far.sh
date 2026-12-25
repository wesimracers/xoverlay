set -o pipefail
mkdir -p out
dotnet build --nologo -v q 2>&1 | grep -E "error|warning|rror\(s\)|arn" | sort -u | cut -c1-300 | tail -40; for t in Wsr.Core.Tests Wsr.Engineer.Tests; do dotnet test tests/$t --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+Passed |\[xUnit" | cut -c1-600 | tail -120; done
