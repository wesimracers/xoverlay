set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~OverlayPull|FullyQualifiedName~OverlayHost|FullyQualifiedName~ViewsHost|FullyQualifiedName~MapHost" --logger "console;verbosity=normal" 2>&1 | grep -v "^ *at System\|^ *at Xunit\|^   at \|xUnit.net\|Restored\| -> " | tail -200
