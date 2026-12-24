set -o pipefail
mkdir -p out
for i in 1 2 3; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --filter "FullyQualifiedName~What_is_said_while_the_line" --logger "console;verbosity=normal" 2>&1 | grep -vE "Passed Wsr|^$" | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --filter "FullyQualifiedName~ChatDeskTests" --logger "console;verbosity=minimal" 2>&1 | grep -vE "Passed Wsr|^$" | head -30; done
