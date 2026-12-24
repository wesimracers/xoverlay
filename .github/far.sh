set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~FactsLookup|FullyQualifiedName~Tests.Words|FullyQualifiedName~FactsExam|FullyQualifiedName~FactsCalls" > out/log.txt 2>&1; grep -E "error|^ +Failed |Passed:|Failed:|^ +(Assert|System)|Expected|Actual|is said as|no bill" -A1 out/log.txt | cut -c1-900 | head -60; cut -c1-400 out/exam-good.txt | head; cut -c1-300 out/exam-bad.txt | head
