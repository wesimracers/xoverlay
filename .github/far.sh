set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~Tables|FullyQualifiedName~WebPages' 2>&1 | grep -avE 'Broken pipe|^\s*$|^\s+Passed |\[xUnit.net|Stack Trace|System\.|InvokeStub|Results File' | cut -c1-600 | head -200
