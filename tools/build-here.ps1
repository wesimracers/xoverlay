# Builds one commit of the app on this PC, checks it, and puts it in the place of the one that runs. Needs nothing installed and no administrator:
# the free .NET SDK of Microsoft, the source and the finished program all go into one folder. When something fails, the running app stays as it is.
#
#   powershell -ExecutionPolicy Bypass -File build-here.ps1 -Commit <40 letters and digits> -Root E:\claude
param([Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit, [Parameter(Mandatory)][string]$Root, [switch]$BuildOnly)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$short = $Commit.Substring(0, 8)
$dotnet = "$Root\dotnet\dotnet.exe"
$source = "$Root\src\$short"
$out = "$Root\builds\$short"
$data = "$env:LOCALAPPDATA\wesimracers"
New-Item -ItemType Directory -Force "$Root\src", "$Root\builds", "$Root\backup" | Out-Null

if (-not (Test-Path $dotnet)) {
    "Getting the .NET SDK from Microsoft"
    Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$Root\dotnet-install.ps1" -UseBasicParsing
    & "$Root\dotnet-install.ps1" -Channel 10.0 -InstallDir "$Root\dotnet" -NoPath | Out-Null
}
$env:DOTNET_ROOT = "$Root\dotnet"
$env:DOTNET_CLI_HOME = "$Root\dotnet-home"
$env:NUGET_PACKAGES = "$Root\nuget"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

if (-not (Test-Path $source)) {
    Invoke-WebRequest "https://github.com/wesimracers/xoverlay/archive/$Commit.zip" -OutFile "$Root\src\$short.zip" -UseBasicParsing
    Expand-Archive "$Root\src\$short.zip" "$Root\src\unpacked-$short" -Force
    Move-Item "$Root\src\unpacked-$short\xoverlay-$Commit" $source
    Remove-Item "$Root\src\unpacked-$short", "$Root\src\$short.zip" -Recurse -Force
}

$clock = [Diagnostics.Stopwatch]::StartNew()
& $dotnet publish "$source\src\Wsr.App\Wsr.App.csproj" -c Release -o $out --self-contained true -p:PublishAot=false "-p:SourceRevisionId=$Commit" -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "The build of $short failed. The running app stays." }
"built $short in $([int]$clock.Elapsed.TotalSeconds) s: $((Get-Item "$out\wesimracers.exe").VersionInfo.ProductVersion)"

Start-Process "$out\wesimracers.exe" -ArgumentList '--check', "`"$out-check`"" -Wait
$check = Get-Content "$out-check\check.txt" -Encoding UTF8
"check: $(@($check | Where-Object { $_ -like 'OK*' }).Count) fine"
$check | Where-Object { $_ -notlike 'OK*' }
if ($check -like 'PROBLEM*') { throw "The check of $short found a problem. The running app stays." }
if ($BuildOnly) { return }

$before = @(Get-Process wesimracers -ErrorAction SilentlyContinue)
$old = $before | Select-Object -First 1 -ExpandProperty Path
if (Test-Path "$data\settings.json") { Copy-Item "$data\settings.json" "$Root\backup\settings-$(Get-Date -Format yyMMdd-HHmmss).json" }
if ($before) {
    # It is asked to close, never killed: it writes down what it has learned.
    taskkill /IM wesimracers.exe | Out-Null
    $before | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue
    if (Get-Process wesimracers -ErrorAction SilentlyContinue) { throw 'The running app did not close within 30 s. It was left alone.' }
}
Start-Process "$out\wesimracers.exe" -ArgumentList '--background' -WorkingDirectory $out
Start-Sleep 6
$now = Get-Process wesimracers -ErrorAction SilentlyContinue
if ($now) { "runs now: $($now.Path)" }
else {
    if ($old) { Start-Process $old -ArgumentList '--background' }
    throw "$short did not stay open. The one before was started again: $old"
}
