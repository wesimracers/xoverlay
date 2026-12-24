set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --logger 'console;verbosity=normal' -p:RunAnalyzers=false --filter 'FullyQualifiedName~OpenAi|FullyQualifiedName~Talk' 2>&1 | grep -vE '^\s*$|^  Passed '
