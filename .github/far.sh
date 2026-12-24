set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~Settings|FullyQualifiedName~UpdateFolders' 2>&1 | grep -vE '^\s*$|^  Passed '
