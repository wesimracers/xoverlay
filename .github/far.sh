set -o pipefail
mkdir -p out
export FILM=$PWD/out/film; dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~OverlayPull|FullyQualifiedName~OverlayHost|FullyQualifiedName~ViewsHost|FullyQualifiedName~TrialTests.Film" 2>&1 | grep -v xUnit.net | cut -c1-600
