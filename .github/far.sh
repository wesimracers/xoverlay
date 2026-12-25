set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u
bin=tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Wsr.TwoUsers/two.ps1 -app out/app/wesimracers.exe -games $bin -out out/two -minutes 12 -seed ${CASE#*-}; code=$?
rm -rf out/app
exit $code
