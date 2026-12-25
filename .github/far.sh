set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; for i in 1 2 3; do dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~OverlayPull|FullyQualifiedName~QuietRace|FullyQualifiedName~OverlayHost|FullyQualifiedName~ViewsHost" 2>&1 | grep -v "xUnit.net" | grep -E "Pull|Failed|Expected|Actual|Total tests|Passed:|OverlayHost|ViewsHost" | cut -c1-260; done
