# Builds one commit of the app on this PC, checks it, and puts it in the place of the one that runs. Needs nothing installed and no administrator:
# the free .NET SDK of Microsoft, the source and the finished program all go into one folder. When something fails, the running app stays as it is, and
# while somebody sits in the car in iRacing it stays too: then the new one is only built.
#
# The build keeps back, with half of the cores and behind all other programs. With all of them a game waits for the processor more than 8 ms late 700 times
# a minute, with half of them never, and it takes the same time.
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
# The settings lie in the folder of this Windows user, or in the one that several share.
$data = "$env:LOCALAPPDATA\wesimracers", "$env:ProgramData\wesimracers"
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
    # Invoke-WebRequest "https://github.com/wesimracers/xoverlay/archive/$Commit.zip" -OutFile "$Root\src\$short.zip" -UseBasicParsing  # 261226-224151 CLA
    Invoke-WebRequest "https://github.com/wesimracers/overlay/archive/$Commit.zip" -OutFile "$Root\src\$short.zip" -UseBasicParsing  # 261226-224151 CLA
    Expand-Archive "$Root\src\$short.zip" "$Root\src\unpacked-$short" -Force
    # Move-Item "$Root\src\unpacked-$short\xoverlay-$Commit" $source  # 261226-224151 CLA
    Move-Item "$Root\src\unpacked-$short\overlay-$Commit" $source  # 261226-224151 CLA
    Remove-Item "$Root\src\unpacked-$short", "$Root\src\$short.zip" -Recurse -Force
}

$clock = [Diagnostics.Stopwatch]::StartNew()
# Whatever this starts has the same place behind the others.
[Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal'
$cores = [Math]::Max(1, [Environment]::ProcessorCount / 2)
& $dotnet publish "$source\src\Wsr.App\Wsr.App.csproj" -c Release -o $out --self-contained true -p:PublishAot=false "-p:SourceRevisionId=$Commit" -v q -nologo "-m:$cores" -nodeReuse:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw "The build of $short failed. The running app stays." }
"built $short in $([int]$clock.Elapsed.TotalSeconds) s: $((Get-Item "$out\wesimracers.exe").VersionInfo.ProductVersion)"

# iRacing publishes whether the driver is in the car. Without the game there is no such memory.
Add-Type -TypeDefinition @'
using System; using System.IO; using System.IO.MemoryMappedFiles; using System.Text;
public static class Seat
{
    public static bool IsTaken()
    {
        try
        {
            using (var map = MemoryMappedFile.OpenExisting("Local\\IRSDKMemMapFileName", MemoryMappedFileRights.Read)) using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
            {
                if ((view.ReadInt32(4) & 1) == 0) return false;
                int newest = 0; for (int i = 1; i < Math.Min(view.ReadInt32(32), 4); i++) if (view.ReadInt32(48 + i * 16) > view.ReadInt32(48 + newest * 16)) newest = i;
                for (int i = 0; i < view.ReadInt32(24); i++)
                {
                    int at = view.ReadInt32(28) + i * 144; var name = new byte[32]; view.ReadArray(at + 16, name, 0, 32);
                    if (Encoding.ASCII.GetString(name).TrimEnd('\0') == "IsOnTrack") return view.ReadByte(view.ReadInt32(52 + newest * 16) + view.ReadInt32(at + 4)) != 0;
                }
                return false;
            }
        }
        catch (FileNotFoundException) { return false; }
    }
}
'@
# The check shows a small window for a moment: not in front of a game.
if ([Seat]::IsTaken()) { 'built, but neither checked nor started: somebody sits in the car. Run the same line again afterwards.'; return }

# What an earlier one has said is no proof for this one.
Remove-Item "$out-check" -Recurse -Force -ErrorAction SilentlyContinue
Start-Process "$out\wesimracers.exe" -ArgumentList '--check', "`"$out-check`"" -Wait
$check = Get-Content "$out-check\check.txt" -Encoding UTF8
"check: $(@($check | Where-Object { $_ -like 'OK*' }).Count) fine"
$check | Where-Object { $_ -notlike 'OK*' }
# One that has died in the middle says in its last line what it was trying.
if ($check -match '^(PROBLEM|TRYING)') { throw "The check of $short found a problem. The running app stays." }
if ($BuildOnly) { return }

$before = @(Get-Process wesimracers -ErrorAction SilentlyContinue)
$old = $before | Select-Object -First 1 -ExpandProperty Path
foreach ($place in $data) {
    if (Test-Path "$place\settings.json") { Copy-Item "$place\settings.json" "$Root\backup\settings-$(Get-Date -Format yyMMdd-HHmmss)-$(if ($place -like "$env:ProgramData*") { 'shared' } else { 'own' }).json" }
}
if ($before) {
    # It is asked to close, never killed: it writes down what it has learned.
    if ((Start-Process "$out\wesimracers.exe" -ArgumentList '--close' -Wait -PassThru).ExitCode -ne 0) { throw 'The running app did not close. It was left alone.' }
    $before | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
}
Start-Process "$out\wesimracers.exe" -ArgumentList '--background' -WorkingDirectory $out
Start-Sleep 6
$now = Get-Process wesimracers -ErrorAction SilentlyContinue
if ($now) { "runs now: $($now.Path)" }
else {
    if ($old) { Start-Process $old -ArgumentList '--background' }
    throw "$short did not stay open. The one before was started again: $old"
}
