set -o pipefail
mkdir -p out
for i in 1 2 3; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --filter "FullyQualifiedName~OpenAi" --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$" | tail -12; done
