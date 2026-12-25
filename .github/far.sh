set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Pretender -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
ls out/app
cat > t.ps1 <<'XXX'
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Speech, System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Hand { [DllImport("user32")] public static extern void keybd_event(byte key, byte scan, uint what, UIntPtr extra); }
'@
$App = (Resolve-Path 'out/app/wesimracers.exe').Path
$Game = (Resolve-Path 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64').Path
$lab = (Resolve-Path 'tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll').Path
New-Item -ItemType Directory -Force out/evening | Out-Null
$Out = (Resolve-Path 'out/evening').Path
$data = "$Out/data"; $ears = "$data/ears"
New-Item -ItemType Directory -Force $ears, "$Out/spoken" | Out-Null

# ---- his free ears ----
$ProgressPreference = 'SilentlyContinue'
$model = 'https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0'
curl.exe -sSL -o engine.zip 'https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg'
Expand-Archive engine.zip engine -Force
Get-ChildItem engine -Recurse -Include onnxruntime.dll, sherpa-onnx-c-api.dll | Copy-Item -Destination $ears
foreach ($name in 'tokens.txt', 'joiner.int8.onnx', 'decoder.int8.onnx', 'encoder.int8.onnx') { curl.exe -sSL -o "$ears/$name" "$model/$name" }
Get-ChildItem $ears | ForEach-Object { "$($_.Name) $($_.Length)" }

# ---- what he says ----
$sentences = 'How is my fuel?', 'What is the gap to the car behind me?', 'Twenty litres and no tyres.', 'Yes.', 'Why do I lose time in the second sector?', '', 'Tell me when the car behind me pits.', 'The rear steps out in the slow corners.', 'Say again?', 'Am I faster than the car in front?'
$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
for ($i = 0; $i -lt $sentences.Count; $i++) {
    $voice.SetOutputToWaveFile(('{0}/spoken/{1:00}.wav' -f $Out, ($i + 1)), $format)
    if ($sentences[$i]) { $voice.Speak($sentences[$i]) } else { $voice.SpeakSsml('<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" xml:lang="en-US"><break time="1500ms"/></speak>') }
}
$voice.Dispose()
$files = Get-ChildItem "$Out/spoken" -Filter *.wav | Sort-Object Name

$on = @{}
foreach ($id in 'relative', 'standings', 'rpm', 'fuel', 'tyres', 'weather', 'sectors', 'info', 'delta', 'inputs', 'now', 'strategy', 'map', 'alerts', 'engineer') { $on[$id] = @{ on = $true } }
$buttons = @{ always = @(@{ input = 'Key:F9'; action = @{ kind = 'app'; command = 'talk' } }, @{ input = 'Key:F10'; action = @{ kind = 'app'; command = 'quick-ask:gap-ahead' } }, @{ input = 'Key:F11'; action = @{ kind = 'app'; command = 'mark' } }) }
@{ general = @{ firstRunDone = $true }; limits = @{ debug = $true }; engineer = @{ on = $true; warningAccepted = 1; language = 'en'; talkLevel = 'talkative' }; buttons = $buttons; overlays = $on } | ConvertTo-Json -Depth 8 | Set-Content -Encoding ascii "$data/settings.json"

function Key($code, $seconds) { [Hand]::keybd_event($code, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds ($seconds * 1000); [Hand]::keybd_event($code, 0, 2, [UIntPtr]::Zero) }
function Length-Of($file) { ((Get-Item $file).Length - 44) / 32000 }
function Start-App { Start-Process $App -ArgumentList '--data', "`"$data`"", '--no-sound', '--spoken', "`"$Out/spoken`"", '--background' -PassThru }

Copy-Item "$Game/Wsr.Pretender.exe" "$Game/iRacingSim64DX11.exe" -Force
$race = Start-Process "$Game/iRacingSim64DX11.exe" -ArgumentList 'iracing', 'scene=busy', 'at=1500', 'minutes=12', "log=$Out/game.txt" -PassThru
Start-Sleep 4
$p = Start-App
Start-Sleep 45
Key 0x7A 0.05
Start-Sleep 3
foreach ($file in $files) {
    $length = Length-Of $file.FullName
    "$(Get-Date -Format HH:mm:ss) says $($file.Name), $([Math]::Round($length, 1)) s"
    Key 0x78 ($length + 0.3)
    Start-Sleep $(if ($file.Name -eq '03.wav') { 6 } else { 14 })
}
Key 0x79 0.05
Start-Sleep 12
"---- the app is killed in the middle of the race at $(Get-Date -Format HH:mm:ss) ----"
Stop-Process $p -Force; $p.WaitForExit()
Copy-Item "$data/debug" "$Out/killed" -Recurse
Start-Sleep 2
$p = Start-App
Start-Sleep 60
Key 0x79 0.05
Start-Sleep 10
$race.Kill()
"---- the game has ended at $(Get-Date -Format HH:mm:ss) ----"
Start-Sleep 8
Start-Process $App -ArgumentList '--data', "`"$data`"", '--close' -Wait
$p.WaitForExit(15000) | Out-Null
"ended: $($p.HasExited)"
foreach ($look in Get-ChildItem "$Out/killed", "$data/debug" -Recurse -Filter *.look) { "== $($look.FullName.Substring($Out.Length)) $($look.Length)"; dotnet $lab look $look.FullName every=100000 | Select-Object -Last 1 }
Get-ChildItem "$Out/killed", "$data/debug" -Recurse -File | ForEach-Object { '{0,10} {1}' -f $_.Length, $_.FullName.Substring($Out.Length) }
Remove-Item $ears, "$data/recordings", "$data/knowledge" -Recurse -Force -ErrorAction SilentlyContinue
XXX
powershell -ExecutionPolicy Bypass -File t.ps1
rm -rf out/app out/evening/spoken
