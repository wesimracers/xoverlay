set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger 'console;verbosity=normal' -p:RunAnalyzers=false --filter 'FullyQualifiedName~Engineer' 2>&1 | grep -vE '^\s*$|^  Passed '; 
