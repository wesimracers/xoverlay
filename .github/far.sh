set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head
mkdir -p s
cat > s/8.txt <<'E'
say == 8. what Windows says
resolution 1920 1080
listen
wait 800
say fewer pixels
resolution 1024 768
say all pixels
resolution 1920 1080
say another scale
scale 2
say the old scale
scale 0
say done
E
cat > s/9.txt <<'E'
say == 9. a bar at the top
screens
open
move 300 0 900 610
where at the upper edge
close
bar 48
screens
open
where with the bar at the top
close
file
open
move 60 48 1000 700
close
times 10 touch
open
show 3
where maximised below the bar
close
times 10
open
show 9
where small again
mousethread 500 58 640 49
where thrown to the bar
show 9
where small again
close
bar 0
screens
open
where without the bar
close
bar 48
open
move 60 40 1000 700
where its title half under the bar
close
times 5
bar 0
open
where the bar is gone
close
E
for n in 8 9; do PROBE_SCRIPT="$(pwd -W)/s/$n.txt" PROBE_FOLDER="$(pwd -W)/data" PROBE_OUT="$(pwd -W)/out/probe-$n.txt" timeout 100 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevProbe" 2>&1 | grep -E "Passed!|Failed!|error" | head -3; cat out/probe-$n.txt; done
