set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~WindowPlaceTests|FullyQualifiedName~OverlayHostTests|FullyQualifiedName~ViewsHostTests|FullyQualifiedName~EdgesWindowTests" --logger "console;verbosity=normal" 2>&1 | tail -120
