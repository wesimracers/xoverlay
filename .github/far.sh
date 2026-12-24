set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~ReviewBill 2>&1 | tail -60; dotnet run --project tools/Wsr.Lab -c Release --no-build -- bill demo:busy other=all; dotnet run --project tools/Wsr.Lab -c Release --no-build -- bill demo:busy
