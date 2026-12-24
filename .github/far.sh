set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*at \|\[PASS\]\|^  Passed" | tail -30
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
out/app/wesimracers.exe --check out/check; grep -v "^OK" out/check/check.txt | head -20; grep -c "^OK" out/check/check.txt
cat > out/e2e.ps1 <<'PS'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n); [DllImport("user32")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b); [DllImport("user32")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags); }'
$A = [System.Windows.Automation.AutomationElement]; $all = [System.Windows.Automation.TreeScope]::Descendants
function Shot($name) { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $p = New-Object System.Drawing.Bitmap $b.Width, $b.Height; [System.Drawing.Graphics]::FromImage($p).CopyFromScreen(0, 0, 0, 0, $p.Size); $p.Save("$name.png") }
function Find($w, $id) { $A::FromHandle($w).FindFirst($all, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, $id))) }
function Read-Page($w) { ($A::FromHandle($w).FindAll($all, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.AutomationId -like 'Text.*' } | ForEach-Object { $_.Current.Name }) -join ' | ' }
$bin = 'tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64'
foreach ($part in @(@('iracing', 'iRacingSim64DX11'), @('lmu', 'Le Mans Ultimate'), @('rf2', 'rFactor2'))) {
    $name, $program = $part
    $out = Join-Path (Get-Location) "out/$name"; New-Item -ItemType Directory -Force $out | Out-Null
    @{ general = @{ firstRunDone = $true } } | ConvertTo-Json | Set-Content -Encoding ascii "$out/settings.json"
    Copy-Item "$bin/Wsr.Pretender.exe" "$bin/$program.exe" -Force
    $game = Start-Process "$bin/$program.exe" -ArgumentList $name,'scene=busy','at=30','speed=16','minutes=9','window=no' -PassThru
    Start-Sleep 2
    $app = Start-Process out/app/wesimracers.exe -ArgumentList '--data', $out -PassThru
    Start-Sleep 8
    $w = [W]::FindWindow('wesimracers.window', [NullString]::Value)
    [void][W]::SetWindowPos($w, [IntPtr](-1), 0, 0, 1024, 740, 0x40)
    (Find $w 'Entry.Before the race').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 3; Shot "$out/before"; "== $name before: $(Read-Page $w)"
    Start-Sleep 245
    (Find $w 'Entry.After the race').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 3; Shot "$out/after"; "== $name after: $(Read-Page $w)"
    [System.Windows.Forms.Clipboard]::Clear()
    (Find $w 'Button.Copy as a picture').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep 2
    $copied = [System.Windows.Forms.Clipboard]::GetImage()
    if ($copied) { $copied.Save("$out/copied.png"); "copied: $($copied.Width) x $($copied.Height)" } else { 'nothing was copied' }
    (Find $w 'Button.Save the picture').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep 3; Shot "$out/saved"; Get-ChildItem "$out/reports" -ErrorAction SilentlyContinue | ForEach-Object { "saved: $($_.Name) $($_.Length)" }
    $app.Refresh(); "$name app: processor $([math]::Round($app.TotalProcessorTime.TotalSeconds, 2)) s, private memory $([math]::Round($app.PrivateMemorySize64 / 1MB)) MB"
    [void][W]::PostMessage([W]::FindWindow('wesimracers.host', [NullString]::Value), 0x8004, [IntPtr]::Zero, [IntPtr]::Zero)
    [void]$app.WaitForExit(15000)
    if (-not $game.HasExited) { $game.Kill(); [void]$game.WaitForExit(5000) }
    Start-Sleep 2
}
PS
powershell -NoProfile -ExecutionPolicy Bypass -File out/e2e.ps1 2>&1 | cut -c1-3000
cat out/iracing/logs/* out/lmu/logs/* out/rf2/logs/* | grep -v " info " | head -30
rm -rf out/app out/e2e.ps1 out/*/recordings out/*/knowledge out/*/settings.json*
