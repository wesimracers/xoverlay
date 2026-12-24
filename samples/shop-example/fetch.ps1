# A complete small add-on for wesimracers, to see how one works. It fetches from no shop: it takes the
# setups of the last two weeks out of a folder on this PC. The description is in docs/SHOPS.md.

# Write your folder here before you allow this add-on in the app.
$source = 'C:\my-setups'

$ErrorActionPreference = 'Stop'
# Every mistake ends with a sentence that the app can show.
trap { $_.Exception.Message; exit 1 }
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

# One text with everything: the race week, an empty folder for the files, the cars and tracks of the driver.
$job = [Console]::In.ReadToEnd() | ConvertFrom-Json

if (-not (Test-Path -LiteralPath $source)) {
    "There is no folder $source. Write yours into fetch.ps1."
    exit 1
}

$since = ([datetime]$job.week.from).AddDays(-14)
$wanted = '.sto', '.blap', '.olap', '.svm', '.zip'
$files = @(Get-ChildItem -LiteralPath $source -File -Recurse | Where-Object { $wanted -contains $_.Extension -and $_.LastWriteTimeUtc -ge $since })

# A shop would be asked here, one file after the other with at least two seconds between them. Its login
# would be $job.login.name and $job.login.password.
$notes = @()
foreach ($file in $files) {
    # Two files can have the same name in two folders, so each gets a number, and files.json tells the name.
    $number = $notes.Count + 1
    $copy = "$number$($file.Extension)"
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $job.folder $copy)
    # Whoever keeps one folder for each car, named like iRacing's, has told the car.
    $notes += @{ file = $copy; name = $file.Name; car = $file.Directory.Name }
    "$number of $($files.Count): $($file.Name)"
}
ConvertTo-Json -InputObject @($notes) | Set-Content -LiteralPath (Join-Path $job.folder 'files.json') -Encoding UTF8

if ($files.Count -eq 0) { "Nothing new in $source." }
