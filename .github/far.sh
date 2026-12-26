set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q --nologo 2>&1 | grep -E " error " | head; dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E " error " | head; dotnet build tests/Wsr.Core.Tests -c Release -v q --nologo 2>&1 | grep -E " error " | head; for p in Engineer App Engineer Core Engineer; do dotnet test tests/Wsr.$p.Tests -c Release --no-build --nologo --logger "console;verbosity=normal" 2>&1 | grep -E " error |Error Message|^  Failed|     Passed:|     Failed:" -A12 | grep -v "^  Passed\|^--\|VSTEST" | tail -60; done
