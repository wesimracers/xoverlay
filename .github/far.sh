set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|wesimracers ->" | sort -u
ls -la out/app/wesimracers.exe
dotnet run --project tools/Wsr.Lab -c Release -- downloads out/user > out/expected.txt
user=$(cygpath -w "$PWD/out/user")
out/app/wesimracers.exe --data "$user" --no-sound &
sleep 20
powershell -NoProfile -Command "Add-Type -AssemblyName System.Windows.Forms,System.Drawing; \$b=New-Object Drawing.Bitmap 1920,1080; [Drawing.Graphics]::FromImage(\$b).CopyFromScreen(0,0,0,0,\$b.Size); \$b.Save('$(cygpath -w "$PWD/out/desktop.png")')"
{ (cd out/user/Documents/iRacing/setups && find . -type f | sed 's#^\./##'); (cd out/user/UserData/player/Settings && find . -type f | sed 's#^\./#LMU/#'); } | LC_ALL=C sort > out/actual.txt
echo "expected $(wc -l < out/expected.txt), there $(wc -l < out/actual.txt)"; diff out/expected.txt out/actual.txt && echo "ALL WHERE THEY BELONG"
grep -aiE "VRS_|token|example\.com" out/user/logs/*.log out/user/shops.json | grep -v '"Name"\|"Was"\|": "[0-9]* [0-9]*"' | head -5
cat out/user/logs/*.log | tail -20
powershell -NoProfile -Command "Get-Process wesimracers | Select-Object WorkingSet64, CPU | Format-List; Stop-Process -Name wesimracers"
sed -i "s#'C:\\\\my-setups'#'$(cygpath -w "$PWD/out/user/Downloads" | sed 's#\\#\\\\#g')'#" samples/shop-example/fetch.ps1; grep -n "source = " samples/shop-example/fetch.ps1
out/app/wesimracers.exe --try-shop samples/shop-example --data "$user" | head -80
out/app/wesimracers.exe --check out/check | tail -5; ls out/check | head -40
rm -rf out/app out/user
