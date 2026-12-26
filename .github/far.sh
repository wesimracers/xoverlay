set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o build/app -p:SourceRevisionId=a6159c30eb71fa4d0fe9db2beccabda1d906069f 2>&1 | grep -aE 'error|warn|->' | tail -5; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -aE 'error|Error'; powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App build/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; code=$?; mkdir -p out/give; cp build/app/wesimracers.exe out/give/; sha256sum out/give/wesimracers.exe; exit $code
