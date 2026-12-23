$ErrorActionPreference='Continue'
function Title($t){ Write-Host "`n=== $t ===" }
New-Item -ItemType Directory -Force C:\lab,out | Out-Null; icacls C:\lab /grant 'Everyone:(OI)(CI)F' | Out-Null
@'
param($tag)
$out="C:\lab\$tag.txt"; "tag $tag" | Out-File $out
(whoami /groups | Select-String 'Mandatory') | Out-File $out -Append
function T($name,[scriptblock]$b){ $sw=[Diagnostics.Stopwatch]::StartNew(); try{ $r=& $b 2>&1 | Out-String; "$name OK $($sw.ElapsedMilliseconds) ms :: $($r.Trim() -replace '\s+',' ')" | Out-File $out -Append }catch{ "$name FAILED $($sw.ElapsedMilliseconds) ms :: $($_.Exception.Message -replace '\s+',' ')" | Out-File $out -Append } }
T 'elevate cmd (runas)' { $p=Start-Process cmd.exe -ArgumentList '/c exit 7' -Verb RunAs -PassThru -ErrorAction Stop; $p.WaitForExit(8000)|Out-Null; "exit $($p.ExitCode)" }
T 'normal exe' { $p=Start-Process cmd.exe -ArgumentList '/c exit 5' -PassThru -ErrorAction Stop; $p.WaitForExit(8000)|Out-Null; "exit $($p.ExitCode)" }
T 'packaged alias winget --version' { & "$env:LOCALAPPDATA\Microsoft\WindowsApps\winget.exe" --version }
T 'packaged alias wt' { $b=@(Get-Process WindowsTerminal -ErrorAction SilentlyContinue).Count; Start-Process "$env:LOCALAPPDATA\Microsoft\WindowsApps\wt.exe" -ArgumentList '-w','new','cmd','/k','title LABWT' -ErrorAction Stop; Start-Sleep 5; "terminals before $b after $(@(Get-Process WindowsTerminal -ErrorAction SilentlyContinue).Count) cmdline: $((Get-CimInstance Win32_Process -Filter "Name='cmd.exe'" | Where-Object CommandLine -like '*LABWT*').CommandLine)" }
$apps=Get-StartApps | Where-Object {$_.AppID -match '!'}; foreach($x in ($apps | Where-Object Name -match 'Terminal|Feedback|Security|Notepad|Snip|Paint|Calc|Photos')){ T "store app $($x.Name)" { $b=(Get-Process).Id; Start-Process explorer.exe "shell:AppsFolder\$($x.AppID)" -ErrorAction Stop; Start-Sleep 5; "new: " + ((Get-Process | Where-Object {$b -notcontains $_.Id}).ProcessName -join ',') } }
"done" | Out-File $out -Append
'@ | Set-Content C:\lab\medium.ps1
function RunMedium($tag){ $u="$env:USERDOMAIN\$env:USERNAME"; $a=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File C:\lab\medium.ps1 $tag"; $p=New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Limited; Register-ScheduledTask -TaskName "lab$tag" -Action $a -Principal $p -Force | Out-Null; Start-ScheduledTask -TaskName "lab$tag"; $sw=[Diagnostics.Stopwatch]::StartNew(); while($sw.Elapsed.TotalSeconds -lt 75 -and -not ((Get-Content "C:\lab\$tag.txt" -ErrorAction SilentlyContinue) -contains 'done')){Start-Sleep 1}; Get-Content "C:\lab\$tag.txt" }
Title 'packages present'; Get-AppxPackage | Where-Object {$_.Name -match 'Terminal|AppInstaller|Notepad|Snip|Paint|Feedback'} | Select-Object Name,Version | Format-Table -Auto
Title 'BEFORE (service normal)'; RunMedium before
sc.exe stop appinfo | Out-Null; sc.exe config appinfo start= disabled | Out-Null; sc.exe stop appinfo | Out-Null; Write-Host "state: $((Get-Service appinfo).Status)"
Title 'BLOCKED (service stopped and disabled)'; RunMedium blocked
sc.exe config appinfo start= demand | Out-Null; Write-Host "restored start type; state: $((Get-Service appinfo).Status) (trigger start should wake it)"
Title 'AFTER (start type restored, not started by hand)'; RunMedium after; Write-Host "state now: $((Get-Service appinfo).Status)"
