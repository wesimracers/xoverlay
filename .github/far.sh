set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head; for i in $(seq 1 14); do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$|   at |Stack Trace" | cut -c1-300 | tail -14; done
