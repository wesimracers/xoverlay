$app = (Resolve-Path out/app/wesimracers.exe).Path
$data = Join-Path (Resolve-Path out).Path 'evening José'
$expected = dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll downloads $data
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 25
$there = @(Get-ChildItem "$data\Documents\iRacing\setups" -Recurse -File | ForEach-Object { $_.FullName.Substring("$data\Documents\iRacing\setups\".Length).Replace('\', '/') }) + @(Get-ChildItem "$data\UserData\player\Settings" -Recurse -File | ForEach-Object { 'LMU/' + $_.FullName.Substring("$data\UserData\player\Settings\".Length).Replace('\', '/') })
"in place $($there.Count) of $($expected.Count)"
Compare-Object $expected $there | Format-Table -AutoSize -Wrap
Get-Content "$data\logs\*.log"
Stop-Process $p; $p.WaitForExit()
$shop = Join-Path (Resolve-Path out).Path 'my shop é'
Copy-Item samples/shop-example $shop -Recurse
(Get-Content "$shop\fetch.ps1" -Raw).Replace("'C:\my-setups'", "'$data\Downloads'") | Set-Content "$shop\fetch.ps1" -Encoding UTF8
& $app --try-shop $shop --data $data | Out-Host
"code $LASTEXITCODE"
Remove-Item $data, $shop -Recurse -Force
