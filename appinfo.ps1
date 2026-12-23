$ErrorActionPreference='Continue'
function Q { sc.exe queryex appinfo | Out-String | Write-Host }
function Title($t){ Write-Host "`n=== $t ===" }
Title 'service config, triggers, state'; sc.exe qc appinfo; sc.exe qtriggerinfo appinfo; Q
Title 'who shares the process'; $p=(Get-CimInstance Win32_Service -Filter "Name='Appinfo'").ProcessId; Get-CimInstance Win32_Service | Where-Object ProcessId -eq $p | Select-Object Name,State,StartMode | Format-Table -Auto
Title 'services that depend on it'; sc.exe enumdepend appinfo
Title 'stop attempts'; foreach($i in 1..4){ $sw=[Diagnostics.Stopwatch]::StartNew(); $o=sc.exe stop appinfo | Out-String; Start-Sleep -Milliseconds 700; $s=(Get-Service appinfo).Status; Write-Host "try $i status=$s ms=$($sw.ElapsedMilliseconds) :: $($o -replace '\s+',' ')"; if($s -eq 'Stopped'){break} }
Title 'disable and stop again'; sc.exe config appinfo start= disabled; sc.exe stop appinfo | Out-Null; Start-Sleep 1; Q
Title 'elevation from this elevated shell while disabled'; $sw=[Diagnostics.Stopwatch]::StartNew(); try{ $r=Start-Process cmd.exe -ArgumentList '/c exit 7' -Verb RunAs -PassThru -Wait -ErrorAction Stop; Write-Host "RUNAS WORKED exit=$($r.ExitCode)" }catch{ Write-Host "RUNAS FAILED in $($sw.ElapsedMilliseconds) ms: $($_.Exception.Message) hr=$($_.Exception.HResult)" }
Title 'elevation from a restricted (medium) process while disabled'
@'
try{ $r=Start-Process cmd.exe -ArgumentList '/c exit 7' -Verb RunAs -PassThru -Wait -ErrorAction Stop; "MEDIUM RUNAS WORKED exit=$($r.ExitCode)" }catch{ "MEDIUM RUNAS FAILED: $($_.Exception.Message)" } | Out-File C:\lab-medium.txt
whoami /groups | Select-String 'Mandatory' | Out-File C:\lab-medium.txt -Append
'@ | Set-Content C:\lab-medium.ps1
icacls C:\ /grant 'Users:(OI)(CI)M' | Out-Null
runas /trustlevel:0x20000 "powershell -NoProfile -ExecutionPolicy Bypass -File C:\lab-medium.ps1"; Start-Sleep 9; Get-Content C:\lab-medium.txt -ErrorAction SilentlyContinue
Title 'normal apps while disabled'; foreach($a in 'notepad.exe','mspaint.exe','explorer.exe ms-settings:','taskmgr.exe','SnippingTool.exe'){ $n,$g=$a -split ' ',2; $sw=[Diagnostics.Stopwatch]::StartNew(); try{ if($g){Start-Process $n $g -ErrorAction Stop}else{Start-Process $n -ErrorAction Stop}; Start-Sleep 3; Write-Host "$a started ($($sw.ElapsedMilliseconds) ms)" }catch{ Write-Host "$a FAILED: $($_.Exception.Message)" } }
Get-Process | Where-Object MainWindowTitle | Select-Object ProcessName,MainWindowTitle | Format-Table -Auto
Title 'packaged apps while disabled'; Get-StartApps | Where-Object AppID -like '*!*' | Select-Object -First 12 | ForEach-Object { $_.Name + ' | ' + $_.AppID }
$apps=Get-StartApps | Where-Object AppID -like '*!*' | Select-Object -First 4; foreach($x in $apps){ $b=(Get-Process).Id; Start-Process explorer.exe "shell:AppsFolder\$($x.AppID)"; Start-Sleep 5; $n=Get-Process | Where-Object {$b -notcontains $_.Id} | Select-Object -Expand ProcessName; Write-Host "$($x.Name) -> new: $($n -join ',')" }
Add-Type -AssemblyName System.Windows.Forms,System.Drawing; $bn=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp=New-Object System.Drawing.Bitmap $bn.Width,$bn.Height; [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0,0,0,0,$bmp.Size); New-Item -ItemType Directory -Force out|Out-Null; $bmp.Save("$PWD\out\during.png")
Title 'does anything restart it by itself'; Q; Get-WinEvent -LogName System -MaxEvents 60 | Where-Object {$_.Message -match 'Application Information|Appinfo'} | Select-Object TimeCreated,Id,Message | Format-List
Title 'restore'; sc.exe config appinfo start= demand; $sw=[Diagnostics.Stopwatch]::StartNew(); sc.exe start appinfo | Out-Null; while((Get-Service appinfo).Status -ne 'Running' -and $sw.ElapsedMilliseconds -lt 8000){Start-Sleep -Milliseconds 50}; Write-Host "running again after $($sw.ElapsedMilliseconds) ms"; Q
Title 'elevation after restore'; try{ $r=Start-Process cmd.exe -ArgumentList '/c exit 7' -Verb RunAs -PassThru -Wait -ErrorAction Stop; Write-Host "RUNAS WORKED exit=$($r.ExitCode)" }catch{ Write-Host "RUNAS FAILED: $($_.Exception.Message)" }
Title 'repeat stop/start 10 times'; $ok=0; foreach($i in 1..10){ sc.exe stop appinfo|Out-Null; $sw=[Diagnostics.Stopwatch]::StartNew(); while((Get-Service appinfo).Status -ne 'Stopped' -and $sw.ElapsedMilliseconds -lt 5000){Start-Sleep -Milliseconds 30}; $a=(Get-Service appinfo).Status; $t=$sw.ElapsedMilliseconds; sc.exe start appinfo|Out-Null; Start-Sleep -Milliseconds 300; Write-Host "$i stop=$a in $t ms, then $((Get-Service appinfo).Status)"; if($a -eq 'Stopped'){$ok++} }; Write-Host "stopped $ok of 10"
