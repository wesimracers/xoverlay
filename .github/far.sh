set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~CockpitOrder|FullyQualifiedName~CockpitSwitch' 2>&1 | grep -vE '^  Passed |^\s*$|^A total|^Starting|^\[xUnit|^Test Run|NETCoreApp|^VSTest|^Results' | head -140
