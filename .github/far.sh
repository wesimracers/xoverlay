set -o pipefail
mkdir -p out

S=$GITHUB_SHA
dotnet publish src/Wsr.App -c Release -o out/a --self-contained true -p:PublishAot=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:RunAnalyzers=false -p:SourceRevisionId=$S -v q 2>&1 | grep -E "rror" | head -5
dotnet publish src/Wsr.App -c Release -o out/b --self-contained true -p:PublishAot=false -p:RunAnalyzers=false -p:SourceRevisionId=$S -v q 2>&1 | grep -E "rror" | head -5
ls -la out/a out/b | grep -i "wesimracers"
cat > run.ps1 <<EOF
"install: " + (Start-Process out\\a\\wesimracers.exe -ArgumentList "--install","--silent" -Wait -PassThru).ExitCode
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
