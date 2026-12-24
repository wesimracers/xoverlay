set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E 'error|warning|rror\(s\)' | sed 's/\[\/.*//' | sort -u | head -60; for t in tests/*/*.csproj; do echo "== $t"; dotnet test $t -c Release --nologo --no-build --logger 'console;verbosity=normal' 2>&1 | grep -vE '^  Passed |^\s*$|^A total|^Starting|^\[xUnit|^Test Run|NETCoreApp|^VSTest|^Results|MethodBaseInvoker|InvokeStub|RuntimeMethodInfo|^  Skipped' | awk '/^  Failed /{n=0} /^Total tests|^     Passed|^     Failed|^ Total time/{print;next} {n++; if(n<=14) print substr($0,1,400)}'; done
