set -o pipefail
mkdir -p out
git apply -R --whitespace=nowarn base.patch && git status --short | head -5; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter "FullyQualifiedName~DirectorEvening|FullyQualifiedName~As_long_as_he_tests|FullyQualifiedName~TargetTalk" 2>&1 | grep -E "FAIL|Failed!|Passed!" | tail
