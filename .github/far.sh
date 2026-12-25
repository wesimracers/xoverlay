set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter "FullyQualifiedName~What_he_holds_in_his_hand|FullyQualifiedName~A_senseless_size|FullyQualifiedName~ClaudeCodeWindows|FullyQualifiedName~How_the_engineer_is_set" 2>&1 | grep -E "FAIL|Failed!|Passed!|error" | cut -c1-260
