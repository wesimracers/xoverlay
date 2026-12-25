set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; for i in 1 2 3 4 5 6 7 8; do dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -A40 -E "^  Failed " | cut -c1-900; done; date -u
