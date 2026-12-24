set -o pipefail
mkdir -p out
mkdir -p out; for i in 1 2; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~TalkReal" 2>&1 | grep -E "^ +Failed |Passed:|Failed:|Total tests|Error Message|^ +(Assert|System|bad|wrong|day)" -A6 | cut -c1-900 | head -30; done
