set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~DebugServiceTests|FullyQualifiedName~OverlayHostTests|FullyQualifiedName~EngineerServiceTests|FullyQualifiedName~EarsServiceTests|FullyQualifiedName~RaceNightTests|FullyQualifiedName~DayOneHostTests" --logger "console;verbosity=normal" 2>&1 | grep -v "^  Passed\|^\s*at System\|^\s*at Xunit\|^\[xUnit" | cut -c1-300 | tail -90
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~DebugServiceTests" --logger "console;verbosity=normal" 2>&1 | grep "^  Passed"
