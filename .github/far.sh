set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~ShopsWindows" --logger "console;verbosity=normal" 2>&1 | grep -vE "^\s+at (System|Xunit|Interpreted|Invoke)" | tail -120
