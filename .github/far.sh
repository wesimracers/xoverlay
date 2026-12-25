set -o pipefail
mkdir -p out

dotnet build tests/Wsr.Core.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head
for i in 1 2 3; do dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~MemoryHistory|FullyQualifiedName~UpdateFolders|FullyQualifiedName~KnowledgeS" 2>&1 | grep -E "Passed!|Failed|\[FAIL" | head; done
dotnet test tests/Wsr.Core.Tests -c Release --nologo --no-build 2>&1 | grep -E "Passed!|Failed|\[FAIL" | head
true
