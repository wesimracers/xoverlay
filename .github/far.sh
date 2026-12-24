set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; for i in $(seq 1 12); do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~OpenAiLiveTests|FullyQualifiedName~OtherAiCostTests" 2>&1 | grep -E "FAIL|Passed!|Failed!"; done; for i in $(seq 1 12); do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~ChatDeskTests" 2>&1 | grep -E "FAIL|Passed!|Failed!"; done
