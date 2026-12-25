set -o pipefail
mkdir -p out

dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
for i in 1 2 3 4 5 6 7 8 9 10; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~LightnessTests" 2>&1 | grep -E "Passed!|Failed|Error Message|no steady|Assert|Expected|Actual|Range|Value" | head -12; done
echo "--- beside a full processor"
for i in 1 2 3 4; do powershell -Command "\$end = (Get-Date).AddSeconds(400); while ((Get-Date) -lt \$end) { for (\$i = 0; \$i -lt 100000; \$i++) { } }" & done
for i in 1 2 3 4 5 6 7 8 9 10; do dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~LightnessTests" 2>&1 | grep -E "Passed!|Failed|Error Message|no steady|Assert|Expected|Actual|Range|Value" | head -12; done
true
