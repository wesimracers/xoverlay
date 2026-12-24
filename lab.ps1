# Which user-level switch really mutes notifications? Shows toasts and takes pictures. Runs in Windows PowerShell 5.1.
New-Item -ItemType Directory -Force out | Out-Null
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
[void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
$app = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width,$b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(0,0,0,0,$bmp.Size); $bmp.Save("$PWD\out\$name.png")
}
function Toast($text) {
  $x = New-Object Windows.Data.Xml.Dom.XmlDocument
  $x.LoadXml("<toast><visual><binding template='ToastGeneric'><text>$text</text><text>quiet test</text></binding></visual></toast>")
  $n = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($app)
  "$text : setting=$($n.Setting)"
  $n.Show((New-Object Windows.UI.Notifications.ToastNotification $x))
}
function Attempt($name) { Toast $name; Start-Sleep 2; Shot $name; Start-Sleep 7 }
$push = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications'
$set = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings'
Get-Process explorer,ShellExperienceHost -ErrorAction SilentlyContinue | Format-Table Name,Id
Attempt 'one-normal'
New-Item -Force $push -ErrorAction SilentlyContinue | Out-Null
Set-ItemProperty $push ToastEnabled 0 -Type DWord
Attempt 'two-toastenabled-0'
Set-ItemProperty $push ToastEnabled 1 -Type DWord
Attempt 'three-toastenabled-1'
New-Item -Force $set -ErrorAction SilentlyContinue | Out-Null
Set-ItemProperty $set NOC_GLOBAL_SETTING_TOASTS_ENABLED 0 -Type DWord
Attempt 'four-noc-0'
Remove-ItemProperty $set NOC_GLOBAL_SETTING_TOASTS_ENABLED
Attempt 'five-noc-removed'
