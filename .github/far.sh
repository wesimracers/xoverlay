set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --logger "console;verbosity=normal" --filter "FullyQualifiedName~SmallPainter|FullyQualifiedName~DrawingTests" 2>&1 | tail -60
