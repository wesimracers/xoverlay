set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
cat > t.ps1 <<'XXX'
$App = (Resolve-Path 'out/app/wesimracers.exe').Path
$Game = (Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64').Path
$lab = (Resolve-Path 'tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll').Path
New-Item -ItemType Directory -Force out/chat | Out-Null
$Out = (Resolve-Path 'out/chat').Path
Copy-Item "$Game/Wsr.Pretender.exe" "$Game/Le Mans Ultimate.exe" -Force
function Content-Of($file) {
    $stream = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite, Delete'); $all = New-Object IO.MemoryStream
    if ($file -like '*.look') { $zip = New-Object IO.Compression.GZipStream($stream, [IO.Compression.CompressionMode]::Decompress); try { $zip.CopyTo($all) } catch { } } else { $stream.CopyTo($all) }
    $stream.Close()
    [Text.Encoding]::GetEncoding(28591).GetString($all.ToArray())
}
function Count-Of($text, $word) { [regex]::Matches($text, $word).Count }
$running = Start-Process "$Game/Le Mans Ultimate.exe" -ArgumentList 'lmu', 'cars=40', 'at=1200', 'minutes=4' -PassThru
Start-Sleep 5
# What stands there really.
$map = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('LMU_Data', 'Read'); $view = $map.CreateViewAccessor(0, 0, 'Read'); $seen = 0
for ($i = 0; $i -lt 40; $i++) { $bytes = New-Object byte[] 2000; [void]$view.ReadArray(62928, $bytes, 0, 2000); if ([Text.Encoding]::GetEncoding(28591).GetString($bytes) -match 'Klatsch') { $seen++ }; Start-Sleep -Milliseconds 100 }
$view.Dispose(); $map.Dispose()
"in the memory of the pretended game the chat was seen in $seen of 40 looks"
& powershell -ExecutionPolicy Bypass -File tools/look-at-game.ps1 -Game lmu -Seconds 6 -Name chat
foreach ($file in Get-ChildItem tools/result -Filter *.look) { $text = Content-Of $file.FullName; "look-at-game.ps1: $($text.Length) bytes, chat $(Count-Of $text 'Klatsch'), contacts $(Count-Of $text 'reported contact')" }
foreach ($debug in $true, $false) {
    $data = "$Out/$debug"
    New-Item -ItemType Directory -Force $data | Out-Null
    $on = @{}; foreach ($id in 'relative', 'standings', 'info', 'alerts', 'engineer', 'chat') { $on[$id] = @{ on = $true } }
    @{ general = @{ firstRunDone = $true }; limits = @{ debug = $debug }; engineer = @{ on = $true; warningAccepted = 1 }; overlays = $on } | ConvertTo-Json -Depth 6 | Set-Content -Encoding ascii "$data/settings.json"
    $p = Start-Process $App -ArgumentList '--data', "`"$data`"", '--background', '--no-sound' -PassThru
    Start-Sleep 40
    "Debug ${debug}: $($p.Threads.Count) threads, folder debug: $(Test-Path "$data/debug")"
    Stop-Process $p -Force; $p.WaitForExit()
    foreach ($file in Get-ChildItem $data -Recurse -File) { $text = Content-Of $file.FullName; if ($file.FullName -like '*\debug\*' -or (Count-Of $text 'Klatsch')) { '  {0}: {1} letters, chat {2}, contacts {3}' -f $file.FullName.Substring($Out.Length), $text.Length, (Count-Of $text 'Klatsch'), (Count-Of $text 'reported contact') } }
    foreach ($look in Get-ChildItem $data -Recurse -Filter *.look) { dotnet $lab look $look.FullName every=100000 | Select-Object -Last 1 }
}
$running.Kill()
XXX
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/chat
