set -o pipefail
mkdir -p out
export FILM=$PWD/out/film; powershell -c "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --filter FullyQualifiedName~TrialTests --logger "console;verbosity=detailed" 2>&1 | tail -30
