set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
out/app/wesimracers.exe --check out/check; grep -v "^OK" out/check/check.txt | head -20; echo "$(grep -c '^OK' out/check/check.txt) lines OK"
mkdir -p out/run/data; printf '{"engineer":{"on":true,"warningAccepted":99,"talkLevel":"Talkative"}}' > out/run/data/settings.json
out/app/wesimracers.exe --data out/run/data --demo --open &
app=$!; sleep 240; kill $app 2>/dev/null; sleep 2
echo "== log"; cat out/run/data/logs/*.log | tail -60
echo "== errors"; grep -i "error\|director" out/run/data/logs/*.log | head -20
echo "== settings"; head -c 1500 out/run/data/settings.json; find out/run/data -type f | head -40
rm -rf out/app
