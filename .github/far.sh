set -o pipefail
mkdir -p out

S=$GITHUB_SHA
dotnet publish src/Wsr.App -c Release -o out/a --self-contained true -p:PublishAot=false -p:RunAnalyzers=false -p:SourceRevisionId=$S -v q 2>&1 | grep -E "rror" | head -5
sed -i "s/return \"±AVG\"/return \"MINE\"/; s/\"±AVG\"/\"MINE\"/" src/Wsr.Core/Overlays/TableParts.cs
dotnet publish src/Wsr.App -c Release -o out/b --self-contained true -p:PublishAot=false -p:RunAnalyzers=false -p:SourceRevisionId=$S -v q 2>&1 | grep -E "rror" | head -5
cat > run.ps1 <<EOF
Start-Process out\\a\\wesimracers.exe -ArgumentList "--install","--silent" -Wait
Start-Process "\$env:LOCALAPPDATA\\Programs\\wesimracers\\wesimracers.exe" -ArgumentList "--background","--no-sound"
Start-Sleep 8
"installed one runs: " + (Get-Process wesimracers | ForEach-Object Path)
"closed: " + (Start-Process out\\b\\wesimracers.exe -ArgumentList "--close" -Wait -PassThru).ExitCode
Start-Process out\\b\\wesimracers.exe -ArgumentList "--background","--no-sound"
Start-Sleep 8
"after the program of the other AI was started: " + (Get-Process wesimracers | ForEach-Object Path)
Start-Process out\\b\\wesimracers.exe -ArgumentList "--close" -Wait
EOF
powershell -ExecutionPolicy Bypass -File run.ps1
rm -rf out/a out/b
