set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~UpdateInstall" --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed|^  Passed|Passed:|Failed:|Assert" | cut -c1-220
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
export SAID="$(pwd -W)/said.txt"
for how in --fall --fall-hard; do
  out/app/wesimracers.exe $how; echo "ended with $?"; sleep 12
  dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Trial" 2>&1 | grep -E "Passed!|Failed!|Assert|error" | cut -c1-200
  echo "== $how"; cut -c1-1600 said.txt
done
echo "== power saver"
powercfg //setactive a1841308-3541-4fab-bc81-f71556f20b4a; powercfg //getactivescheme
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~Trial" 2>&1 | grep -E "Passed!|Failed!|Assert" | cut -c1-200
grep power said.txt
rm -rf out/app
