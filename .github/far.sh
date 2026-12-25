set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release -p:RunAnalyzers=false --logger 'console;verbosity=minimal' 2>&1 | tail -80
