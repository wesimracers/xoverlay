set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --filter "FullyQualifiedName~SmallPainter" 2>&1 | tail -40
