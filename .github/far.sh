set -o pipefail
mkdir -p out
cat > prep.ps1 <<'P'
Set-NetFirewallProfile -All -Enabled True -NotifyOnListen True
$src = 'using System.Net; using System.Net.Sockets; using System.Threading; public class P { public static void Main() { var l = new TcpListener(IPAddress.Any, 45679); l.Start(); Thread.Sleep(60000); } }'
Add-Type -TypeDefinition $src -OutputAssembly "$PWD\out\racetool.exe" -OutputType ConsoleApplication
P
powershell -NoProfile -ExecutionPolicy Bypass -File prep.ps1
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
export RACETOOL="$(cygpath -w $PWD/out/racetool.exe)" REPORT="$(cygpath -w $PWD/out/report.txt)"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryTests" 2>&1 | tail -15
cat out/report.txt
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~GuardStartTests|FullyQualifiedName~QuietRaceTests" 2>&1 | tail -30
rm -f out/racetool.exe
