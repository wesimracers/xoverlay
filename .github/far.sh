set -o pipefail
mkdir -p out
for i in 1 2 3; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --logger "console;verbosity=normal" --filter "FullyQualifiedName~Viewers_cannot_tell" 2>&1 | grep -E "WHERE|Passed |Failed " | cut -c1-1500; done
