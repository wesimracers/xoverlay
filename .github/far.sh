set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests --nologo -p:RunAnalyzers=false --filter 'FullyQualifiedName~OverlayHost|FullyQualifiedName~Backup|FullyQualifiedName~Script|FullyQualifiedName~DayOne' 2>&1 | grep -aE '^  Failed|Passed!|Failed!|Error Message|Expected|Actual|Range|\.cs:line' -A1 | cut -c1-260 | head -50
