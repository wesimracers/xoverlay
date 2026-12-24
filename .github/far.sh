set -o pipefail
mkdir -p out
mkdir -p out; export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~Tests.Words|FullyQualifiedName~FactsExamTests|FullyQualifiedName~FactsCalls' > out/log.txt 2>&1; grep -E 'error|Failed Wsr|Collection: |Passed:|Failed:' out/log.txt | cut -c1-1500 | head -60
