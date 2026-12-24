set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -p:RunAnalyzers=false 2>&1 | grep -E "warning IL|error" | sort -u | head
for on in false true; do
mkdir -p out/$on; echo "{\"general\":{\"firstRunDone\":true,\"startHidden\":true},\"engineer\":{\"on\":$on,\"warningAccepted\":1,\"talkLevel\":\"Talkative\"}}" > out/$on/settings.json
(cd out && ./app/wesimracers.exe --data "$(cygpath -w $PWD/$on)" --demo --no-sound --background & echo started)
sleep 130; tasklist | grep -i wesimracers; taskkill //IM wesimracers.exe //F; sleep 2
done
echo "== with him"; grep -v TRIAL out/true/logs/*.log | cut -c1-200 | tail -45
for on in false true; do echo "== engineer $on: worst steps per second in ms, after the first 15"; grep -h TRIAL out/$on/logs/*.log | tail -n +16 | awk "{print \$6}" | sort -n | awk "{v[NR]=\$1} END {print NR \" seconds, median \" v[int(NR/2)] \", 90 % \" v[int(NR*0.9)] \", longest \" v[NR-3] \" \" v[NR-2] \" \" v[NR-1] \" \" v[NR]}"; done
echo "== his own part"; grep -h TRIAL out/true/logs/*.log | tail -n +16 | awk "{print \$10}" | sort -n | awk "{v[NR]=\$1} END {print \"worst frame of a second: median \" v[int(NR/2)] \", 90 % \" v[int(NR*0.9)] \", longest \" v[NR-3] \" \" v[NR-2] \" \" v[NR-1] \" \" v[NR] \" ms\"}"
grep -h TRIAL out/true/logs/*.log | tail -n +16 | awk "{f+=\$8; b+=\$12} END {print f \" frames, \" b/f \" bytes per frame\"}"
rm -rf out/app; true
