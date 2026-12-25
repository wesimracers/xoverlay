set -o pipefail
mkdir -p out
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-here.ps1 -Commit 2ca486252ffb4bf32df92f222223a004ba33326f -Root 'D:\a\pc' ; echo "first: $?"
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-here.ps1 -Commit 2ca486252ffb4bf32df92f222223a004ba33326f -Root 'D:\a\pc' ; echo "second, with one that runs: $?"
sleep 5; powershell -NoProfile -Command "Get-Process wesimracers | Select-Object Path,Id,@{n='MB';e={[int](\$_.PrivateMemorySize64/1MB)}} | Format-List"
tail -5 "$LOCALAPPDATA/wesimracers/logs/wesimracers.log"; ls "D:\a\pc"
