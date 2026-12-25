set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --filter "FullyQualifiedName~OverlayHost|FullyQualifiedName~ViewsHost" --logger "console;verbosity=normal" 2>&1 | grep -E "Error Message|Failed|Passed:|Failed:| s\]|error" -A5 | tail -60; test ${PIPESTATUS[0]} -eq 0
