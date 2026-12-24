set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head; for i in 1 2 3 4 5 6; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~OpenAi" --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$" | tail -12; done
