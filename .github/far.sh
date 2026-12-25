set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u
L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; ls tools/Wsr.Lab/bin/Release/net10.0/*.dll | head
( $L pages out/p860 size=860x560 scale=1 > out/cut860.txt 2>&1 ) &
( $L pages out/p1180 size=1180x820 scale=1 > out/cut1180.txt 2>&1 ) &
( $L pages out/p1920 size=1920x1080 scale=1 > out/cut1920.txt 2>&1 ) &
wait
( $L pages out/p860x15 size=1290x840 scale=1.5 > out/cut860x15.txt 2>&1 ) &
( $L pages out/p1180x15 size=1770x1230 scale=1.5 > out/cut1180x15.txt 2>&1 ) &
( $L pages out/p1920x15 size=1920x1080 scale=1.5 > out/cut1920x15.txt 2>&1 ) &
wait
mkdir -p out/ov
for s in busy dry drying lmu; do $L overlays out/ov/$s.png scene=$s > out/ov/$s.txt 2>&1; done
$L overlays out/ov/busy15.png scene=busy scale=1.5
$L screen out/ov/screen.png; $L screen out/ov/screen1440.png width=2560 height=1440 pixels=24
$L views out/ov/views; $L views out/ov/viewsblind colours=blind; $L views out/ov/viewsbright ground=bright
$L cockpit out/ov/cockpit.png; $L cockpit out/ov/cockpit-blind.png colors=blind; $L cockpit out/ov/cockpit-bright.png ground=bright
$L tables out/ov/tables; $L target out/ov/target.png; $L target out/ov/target-blind.png colours=blind; $L chat out/ov/chat.png
$L track out/ov/track.png busy; $L icon out/ov/app.ico
cat out/cut*.txt; du -sh out; find out -name "*.png" | wc -l
