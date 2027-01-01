set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o build/app -p:SourceRevisionId=fd5240d0cba1fcdd566ab0b53f7c1c6508f0c7c7 2>&1 | grep -aE 'error|warn|->' | tail -5; mkdir -p out/give; cp build/app/wesimracers.exe out/give/; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -aE 'error|Error'; powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App build/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; code=$?; sha256sum out/give/wesimracers.exe; exit $code
