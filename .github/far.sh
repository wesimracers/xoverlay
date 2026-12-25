set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
for i in 1 2 3; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Frames_without_news" 2>&1 | grep -E "Passed!|Failed!|frames" ; done
for i in 1 2; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Director" 2>&1 | grep -E "Passed!|Failed!|frames|\[FAIL" ; done; true
