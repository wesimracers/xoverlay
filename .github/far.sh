set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
out/app/wesimracers.exe --check out/check; grep -v "^OK" out/check/check.txt | head -20; echo "$(grep -c '^OK' out/check/check.txt) lines OK"
cat > shot.ps1 <<'PS'
Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
foreach ($name in 'on') {
  $data = "$pwd/out/run-$name"
  New-Item -ItemType Directory -Force $data | Out-Null
  $on = if ($name -eq 'on') { 'true' } else { 'false' }
  "{`"engineer`":{`"on`":$on,`"warningAccepted`":1,`"talkLevel`":`"Talkative`"},`"general`":{`"startHidden`":true,`"firstRunDone`":true},`"overlays`":{`"engineer`":{`"on`":true}}}" | ForEach-Object { [IO.File]::WriteAllText("$data/settings.json", $_) }
  $p = Start-Process "$pwd/out/app/wesimracers.exe" -ArgumentList '--demo', '--no-sound', '--background', '--data', $data -PassThru
  Start-Sleep 60
  $p.Refresh(); $before = $p.TotalProcessorTime.TotalSeconds; $since = Get-Date
  for ($i = 1; $i -le 28; $i++) {
    Start-Sleep 15
    if ($i % 4 -eq 0) {
      $size = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
      $picture = New-Object System.Drawing.Bitmap $size.Width, $size.Height
      $canvas = [System.Drawing.Graphics]::FromImage($picture)
      $canvas.CopyFromScreen(0, 0, 0, 0, $size)
      $picture.Save("$pwd/out/$name-$i.png")
    }
  }
  $p.Refresh(); $spent = $p.TotalProcessorTime.TotalSeconds - $before; $time = ((Get-Date) - $since).TotalSeconds
  "engineer ${name}: running $(-not $p.HasExited), $([math]::Round($spent, 2)) s of processor in $([math]::Round($time)) s = $([math]::Round(100 * $spent / $time / [Environment]::ProcessorCount, 2)) % of this PC, private $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB, threads $($p.Threads.Count), handles $($p.HandleCount)"
  if (-not $p.HasExited) { Stop-Process -Id $p.Id }
  Start-Sleep 2
  Get-ChildItem "$data/logs" -Filter *.log | ForEach-Object { Get-Content $_.FullName } | Select-Object -Last 45
  "files: " + ((Get-ChildItem $data -Recurse -File | ForEach-Object { $_.FullName.Substring($data.Length + 1) }) -join ', ')
}
PS
powershell -ExecutionPolicy Bypass -File shot.ps1
true || dotnet test tests/Wsr.App.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=detailed' --filter FullyQualifiedName~He_talks_and_the_race 2>&1 | grep -vE '^\s*$|Stack' | cut -c1-260 | tail -60
rm -rf out/app
