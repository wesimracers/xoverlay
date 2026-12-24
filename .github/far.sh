set -o pipefail
mkdir -p out
stick="$RUNNER_TEMP/stick"; mkdir -p "$stick"
echo "--- the key, as the person who releases makes it"
printf 'correct horse battery\ncorrect horse battery\n' | dotnet run --project tools/Wsr.Sign -- new-key "$stick"; echo "new-key ended with $?"
ls "$APPDATA/wesimracers release" "$stick"; grep -vc '^#' src/Wsr.Core/Update/update-keys.txt
dotnet run --project tools/Wsr.Sign -- ready notes.md; echo "ready ended with $?"; cat notes.md
sed -i 's#https://github.com/wesimracers/xoverlay/releases/latest/download/update.txt#http://127.0.0.1:18231/update.txt#; s#https://github.com/wesimracers/xoverlay/releases/download/#http://127.0.0.1:18231/download/#' src/Wsr.Core/Update/UpdateNews.cs
sed -i 's#^        if (GoesBack()) return 0;#        if (GoesBack()) return 0;\n        if (Version.Minor == 4 \&\& File.Exists(Path.Combine(OwnFolder, "crash-now"))) Environment.FailFast("test");#' src/Wsr.App/Program.cs
sed -i 's#^        if (!_work.IsCompleted)#        if (_work.IsCompleted \&\& Update.Step == UpdateStep.Found \&\& Environment.GetEnvironmentVariable("WSR_TAKE") == "1") TakeUpdate();\n        if (!_work.IsCompleted)#' src/Wsr.App/Host/UpdateService.cs
printf '\n## 1.4.0\n- New: something for the test.\n' >> docs/CHANGES.md
git diff --stat
for v in 1.3.4 1.4.0; do
  sed -i "s|<Version>.*</Version>|<Version>$v</Version>|" Directory.Build.props
  dotnet publish src/Wsr.App -c Release -o t/$v -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
done
ls -l t/*/wesimracers.exe
echo "--- signing"
echo 'wrong password here' | dotnet run --project tools/Wsr.Sign -- sign t/1.4.0/wesimracers.exe; echo "sign ended with $?"
echo 'correct horse battery' | dotnet run --project tools/Wsr.Sign -- sign t/1.4.0/wesimracers.exe; echo "sign ended with $?"
mkdir -p www/download/v1.4.0; cp t/1.4.0/update.txt www/; cp t/1.4.0/wesimracers.exe www/download/v1.4.0/
cat > chain.ps1 <<'PS'
$server = Start-Process python -ArgumentList '-m', 'http.server', '18231', '--bind', '127.0.0.1', '-d', "$pwd\www" -PassThru -WindowStyle Hidden
Start-Sleep 2
$home1 = "$env:LOCALAPPDATA\Programs\wesimracers"; $exe = "$home1\wesimracers.exe"; $data = "$env:LOCALAPPDATA\wesimracers"
function State($when) {
  "== $when"
  Get-Process wesimracers -ErrorAction SilentlyContinue | ForEach-Object { "runs: $($_.Path) $($_.MainModule.FileVersionInfo.FileVersion)" }
  Get-ChildItem $home1 -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.VersionInfo.FileVersion)" }
  "entry: " + (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\wesimracers' -ErrorAction SilentlyContinue).DisplayVersion
  if (Test-Path "$data\versions.json") { (Get-Content "$data\versions.json" | Where-Object { $_ -match 'trying|starts|unwanted|didNot' }) -join ' ' }
}
$p = Start-Process t\1.3.4\wesimracers.exe -ArgumentList '--install', '--silent' -PassThru; $null = $p.Handle; $p.WaitForExit(60000) | Out-Null; "installing ended with $($p.ExitCode)"
New-Item -ItemType Directory -Force $data | Out-Null
'{"general":{"firstRunDone":true}}' | Set-Content -Encoding ascii "$data\settings.json"
$env:WSR_TAKE = '1'
Start-Process $exe
Start-Sleep 10
State 'before'
$watch = [Diagnostics.Stopwatch]::StartNew()
while ($watch.Elapsed.TotalSeconds -lt 90 -and -not (Get-Process wesimracers -ErrorAction SilentlyContinue | Where-Object { $_.MainModule.FileVersionInfo.FileVersion -like '1.4.0*' })) { Start-Sleep -Milliseconds 500 }
Start-Sleep 5
State 'after the update'
Get-Content "$data\logs\*.log" | Select-Object -Last 12
$env:WSR_TAKE = ''
"== it does not start any more"
Get-Process wesimracers | Stop-Process -Force
New-Item -ItemType File "$data\crash-now" | Out-Null
foreach ($i in 1..3) { Start-Process $exe; Start-Sleep 6; State "start $i" }
Get-Content "$data\logs\*.log" | Select-Object -Last 6
$p = Start-Process $exe -ArgumentList '--uninstall', '--silent', '--delete-data' -PassThru; $null = $p.Handle; $p.WaitForExit(60000) | Out-Null; "removing ended with $($p.ExitCode)"
"left: $((Get-ChildItem $home1, $data -ErrorAction SilentlyContinue).Count), entry $(Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\wesimracers'), in Temp: $((Get-ChildItem "$env:LOCALAPPDATA\Temp\wesimracers-removed-*").Count)"
Stop-Process $server
PS
echo "--- the whole way on real Windows"
pwsh -NoProfile -File chain.ps1 2>&1 | grep -v "^$" | cut -c1-260
rm -rf t www
