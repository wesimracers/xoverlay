set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -40;  dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~Cockpit' 2>&1 | grep -vE '^  Passed |^\s*$|^A total|^Starting|^\[xUnit|^Test Run|NETCoreApp|^VSTest|^Results|MethodBaseInvoker|InvokeStub|RuntimeMethodInfo' | awk '/^  Failed /{n=0} /^Total tests|^     Passed|^     Failed|^ Total time/{print;next} {n++; if(n<=14) print substr($0,1,400)}'
