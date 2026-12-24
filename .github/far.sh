set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
cat > out/quit.ps1 <<'PS'
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n); [DllImport("user32")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b); }'
$p = Start-Process out/app/wesimracers.exe -ArgumentList '--demo','--data',(Join-Path (Get-Location) 'out/demo') -PassThru
Start-Sleep 25
$one = $p.TotalProcessorTime.TotalSeconds; $p.Refresh(); $one = $p.TotalProcessorTime.TotalSeconds
Start-Sleep 150
$p.Refresh(); $two = $p.TotalProcessorTime.TotalSeconds
"processor in 150 s: $($two - $one) s, memory $([math]::Round($p.PrivateMemorySize64 / 1MB)) MB"
$w = [W]::FindWindow('wesimracers.host', [NullString]::Value)
"window $w, asked to quit: $([W]::PostMessage($w, 0x8004, [IntPtr]::Zero, [IntPtr]::Zero))"
$p.WaitForExit(15000)
PS
powershell -NoProfile -ExecutionPolicy Bypass -File out/quit.ps1
find out/demo -type f | head -40
cat out/demo/logs/* | tail -40
rm -rf out/app out/quit.ps1
