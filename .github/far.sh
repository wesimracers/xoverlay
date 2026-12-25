set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | cut -c1-300
mkdir -p out
cat > plant.ps1 <<'PS'
param([string]$place)
New-Item -ItemType Directory -Force C:\planted | Out-Null
Set-Content C:\planted\overlay.json '{"windows":{}}'
if (-not (Get-SmbShare -Name planted -ErrorAction SilentlyContinue)) { New-SmbShare -Name planted -Path C:\planted -ReadAccess Everyone | Out-Null }
$folder = Join-Path $env:APPDATA 'InputForge'
New-Item -ItemType Directory -Force $folder | Out-Null
$path = ($place + '\OverlayApp.exe').Replace('\', '\\')
Set-Content (Join-Path $folder 'config.json') ('{"Profiles":[{"Name":"P","Mappings":[{"Input":"Key:F5","Action":{"Type":"Launch","Path":"' + $path + '"}}]}]}')
PS
cat > seen.ps1 <<'PS'
$me = [Environment]::UserName
Get-SmbSession | ForEach-Object { "a server saw a login: account is mine = $($_.ClientUserName -like "*$me"), open files $($_.NumOpens)" }
if (-not (Get-SmbSession)) { "no server saw a login" }
PS
export REPORT="$PWD/out/share.txt"
echo "--- before"; powershell -NoProfile -ExecutionPolicy Bypass -File seen.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File plant.ps1 -place '\\127.0.0.1\planted'
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryShare" 2>&1 | tail -2 | cut -c1-200
cat out/share.txt
echo "--- after the first start"; powershell -NoProfile -ExecutionPolicy Bypass -File seen.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File plant.ps1 -place '\\192.0.2.77\racing'
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryShare" 2>&1 | tail -2 | cut -c1-200
echo "--- a server that does not answer"; cat out/share.txt
