set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head; mkdir -p out; WSR_OUT=$PWD/out dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q --no-build --filter 'FullyQualifiedName~Facts' 2>&1 | tail -120
