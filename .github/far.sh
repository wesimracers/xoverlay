set -o pipefail
mkdir -p out
mkdir -p out; export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~FactsLookup|FullyQualifiedName~FactsPicture' > out/log.txt 2>&1; grep -vE '^ +(Passed|at) |xUnit.net|^\s*$|^ +(Error Message|Stack Trace):' out/log.txt | cut -c1-1500 | head -40
