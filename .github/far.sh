set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --filter "FullyQualifiedName~TargetService" --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+at |Determining|restored" | tail -60
