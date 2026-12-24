set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
cat > play.ps1 <<"PS"
New-Item -ItemType Directory -Force out/demo | Out-Null
@{ general = @{ firstRunDone = $true; startHidden = $true }; engineer = @{ on = $true; language = "pt-BR"; warningAccepted = 9 } } | ConvertTo-Json -Depth 5 | Set-Content -Encoding ascii out/demo/settings.json
$p = Start-Process out/app/wesimracers.exe -ArgumentList "--demo","--no-sound","--data","out/demo","--background" -PassThru
Start-Sleep 240
$p.Refresh(); if ($p.HasExited) { "PROBLEM: ended with $($p.ExitCode)" } else { "alive after 240 s, private memory $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB, processor $([math]::Round($p.TotalProcessorTime.TotalSeconds, 1)) s"; Stop-Process $p; $p.WaitForExit() }
Get-ChildItem -Recurse out/demo -Filter *.log | Get-Content | Select-Object -Last 80
PS
powershell -ExecutionPolicy Bypass -File play.ps1 2>&1 | tail -100; rm -rf out/app out/demo
