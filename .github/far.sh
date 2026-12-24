set -o pipefail
mkdir -p out
cat > front.ps1 <<"PS1"
Add-Type -Namespace W -Name U -MemberDefinition "[DllImport(\"user32\")] public static extern System.IntPtr GetForegroundWindow(); [DllImport(\"user32\")] public static extern uint GetWindowThreadProcessId(System.IntPtr h, out uint p);"
$id = 0; [void][W.U]::GetWindowThreadProcessId([W.U]::GetForegroundWindow(), [ref]$id)
"FRONT $id $((Get-Process -Id $id -ErrorAction SilentlyContinue).ProcessName)  strangers: $((Get-Process | Where-Object { $_.ProcessName -match "WsrFake|Strangers" } | ForEach-Object { $_.ProcessName }) -join ", ")"
PS1
one() { echo "=== $1"; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~QuietRaceTests.$1" 2>&1 | grep -E "Failed!|Passed!|Expected|Actual" | head -4; powershell -File front.ps1; }
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | head; powershell -File front.ps1
one A_popup; one A_popup; one A_program; one A_popup; one A_program; one A_program; echo "=== all"; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Failed!|Passed!"; powershell -File front.ps1; echo "=== all"; dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build 2>&1 | grep -E "FAIL|Failed!|Passed!"
