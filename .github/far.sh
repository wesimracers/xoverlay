set -o pipefail
mkdir -p out
f="FullyQualifiedName~OverlayPullTests|FullyQualifiedName~OverlayHostTests|FullyQualifiedName~MapHostTests|FullyQualifiedName~ViewsHostTests"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter "$f" --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit" | grep -v "   at System\|   at Xunit"
echo "=== the kind of window that older Windows needs"
sed -i 's/Build >= 26100 ? Glass.Bitmap : Glass.Layered/Build >= 99999 ? Glass.Bitmap : Glass.Layered/' src/Wsr.App/Host/OverlayHost.cs; grep -n 'Build >= 99999' src/Wsr.App/Host/OverlayHost.cs | cut -c1-60
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter "$f" --logger "console;verbosity=normal" 2>&1 | grep -v "^\[xUnit" | grep -v "   at System\|   at Xunit"
true
