set -o pipefail
mkdir -p out
export REPORT="$(cygpath -w $PWD/out/report.txt)"
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryAttack" 2>&1 | tail -8
cat out/report.txt
cat > list.ps1 <<'P'
$words = 'consent|credential|securit|permission|password|certificat|firewall|smart ?screen|defender|hello|authent|sign.?in|logon|log on|encrypt|bitlocker|trust|privacy|biometr|account|admin|elevat|protect|allow'
$places = @("$env:windir\System32\*.exe", "$env:windir\SystemApps\*\*.exe", "$env:windir\*.exe", "$env:windir\ImmersiveControlPanel\*.exe")
Get-Item $places -ErrorAction SilentlyContinue | ForEach-Object { $v = $_.VersionInfo; if ("$($_.BaseName) $($v.FileDescription)" -match $words) { "{0} | {1} | {2}" -f $_.BaseName, $v.FileDescription, $_.DirectoryName.Replace($env:windir, '~') } }
P
powershell -NoProfile -ExecutionPolicy Bypass -File list.ps1 | tee out/security-programs.txt
