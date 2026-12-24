set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -vE "^  Passed |^\s*$|^A total|^Starting|^\[xUnit|^Test Run|NETCoreApp|^VSTest|^Results|MethodBaseInvoker|InvokeStub|RuntimeMethod|^  Skipped" | cut -c1-300 | head -80
