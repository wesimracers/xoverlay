set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --logger 'console;verbosity=normal' --no-build --filter "FullyQualifiedName~HearingTests|FullyQualifiedName~FactsExamRunTests" 2>&1 | grep -v '^ *at \|Stack Trace\|^ *Passed ' | cut -c1-600 | head -190
