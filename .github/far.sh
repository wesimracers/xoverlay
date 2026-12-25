set -o pipefail
mkdir -p out
export WSR_ORDERS=400; timeout 1350 dotnet test tests/Wsr.Engineer.Tests -p:RunAnalyzers=false --nologo --filter "FullyQualifiedName~StopVoiceTests.Whatever" --logger "console;verbosity=normal" 2>&1 | grep -vE "\[xUnit|^   at " | cut -c1-500 | tail -90
