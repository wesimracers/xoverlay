set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --logger 'console;verbosity=normal' -p:RunAnalyzers=false --filter 'FullyQualifiedName~TalkRadio|FullyQualifiedName~TalkVoice' 2>&1 | grep -vE '^\s*$|^  Passed '
