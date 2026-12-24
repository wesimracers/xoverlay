set -o pipefail
mkdir -p out
export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~FactsExam|FullyQualifiedName~Tests.Words|FullyQualifiedName~FactsCalls|FullyQualifiedName~FactsSeek' > out/log.txt 2>&1; grep -vE '^ +(Passed|at) |xUnit.net|^\s*$|^ +(Error Message|Stack Trace):' out/log.txt | cut -c1-700 | head -40; grep -oE 'Passed +Wsr\S+Facts\S+ \[[^]]*\]' out/log.txt | sed 's/.*FactTests.//' | sort | head -80
