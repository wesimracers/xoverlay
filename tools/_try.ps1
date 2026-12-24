Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$out = (Resolve-Path out).Path
function Shot($name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$out/$name.png")
}
function Cost($p, $what) {
    $p.Refresh(); $before = $p.TotalProcessorTime; Start-Sleep 20; $p.Refresh()
    '{0}: {1:F0} ms processor time in 20 s, private memory {2:F1} MB, {3} threads, {4} handles, all together {5:F0} ms' -f $what, ($p.TotalProcessorTime - $before).TotalMilliseconds, ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.HandleCount, $p.TotalProcessorTime.TotalMilliseconds
}
$app = (Resolve-Path out/app/wesimracers.exe).Path
$data = "$env:TEMP\evening"
$expected = dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll downloads $data
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
for ($i = 0; $i -lt 20; $i++) { Start-Sleep 2; if ($i -ge 7) { Shot ('toast-{0:00}' -f $i) } }
$there = @(Get-ChildItem "$data\Documents\iRacing\setups" -Recurse -File | ForEach-Object { $_.FullName.Substring("$data\Documents\iRacing\setups\".Length).Replace('\', '/') }) + @(Get-ChildItem "$data\UserData\player\Settings" -Recurse -File | ForEach-Object { 'LMU/' + $_.FullName.Substring("$data\UserData\player\Settings\".Length).Replace('\', '/') })
"in place $($there.Count) of $($expected.Count)"
Compare-Object $expected $there
Cost $p 'sorting is on'
Get-Content "$data\logs\*.log"
Stop-Process $p; $p.WaitForExit()
# Everything off.
$book = Get-Content "$data\shops.json" -Raw
$book.Substring(0, 60)
$book -replace '"Wish": 1', '"Wish": 2' | Set-Content "$data\shops.json" -Encoding ascii
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
Start-Sleep 12
Cost $p 'everything of the shops off'
Stop-Process $p; $p.WaitForExit()
$book -replace '"Wish": 1', '"Wish": 0' | Set-Content "$data\shops.json" -Encoding ascii
$p = Start-Process $app -ArgumentList '--data', "`"$data`"", '--no-sound' -PassThru
Start-Sleep 12
Shot 'window'
Stop-Process $p; $p.WaitForExit()
