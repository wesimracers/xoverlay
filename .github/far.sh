set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o build/app -p:SourceRevisionId=631a99d33275e2a36198c1fe2e56db96513f6a45 2>&1 | grep -aE 'error|warn|->' | tail -5; mkdir -p out/give; cp build/app/wesimracers.exe out/give/; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -aE 'error|Error'; powershell -NoProfile -ExecutionPolicy Bypass -File tools/beside-a-game.ps1 -App build/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; code=$?; sha256sum out/give/wesimracers.exe; exit $code
