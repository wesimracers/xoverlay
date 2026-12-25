set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Night|FullyQualifiedName~DayOne|FullyQualifiedName~Buttons|FullyQualifiedName~Strategy|FullyQualifiedName~Timing"
