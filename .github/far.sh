set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -p:RunAnalyzers=false 2>&1 | grep -E "warning IL|error" | sort -u | head
for on in false true; do
mkdir -p out/$on; echo "{\"general\":{\"firstRunDone\":true,\"startHidden\":true},\"engineer\":{\"on\":$on,\"warningAccepted\":1,\"talkLevel\":\"Quiet\"}}" > out/$on/settings.json
(cd out && ./app/wesimracers.exe --data "$(cygpath -w $PWD/$on)" --demo --no-sound --background & echo started)
for t in 10 30 60 100 140; do sleep $([ $t = 10 ] && echo 10 || ([ $t = 30 ] && echo 20 || ([ $t = 60 ] && echo 30 || echo 40))); powershell -Command "\$p = Get-Process wesimracers; \"engineer $on after $t s: private {0:F1} MB, working set {1:F1} MB, {2} threads, {3} handles\" -f (\$p.PrivateMemorySize64/1MB), (\$p.WorkingSet64/1MB), \$p.Threads.Count, \$p.HandleCount"; done
grep "engineer:" out/$on/logs/*.log | tail -8 | cut -c1-160
taskkill //IM wesimracers.exe //F; sleep 2
done
rm -rf out/app; true
