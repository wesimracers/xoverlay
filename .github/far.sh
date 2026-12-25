set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head
mkdir -p s
cat > s/10.txt <<'E'
say == 10. minimised, and then the desk gets smaller
resolution 1920 1080
open
move 1000 420 900 610
show 6
where minimised
resolution 1024 768
where with fewer pixels, still minimised
open
where the sign beside the clock
close
file
resolution 1920 1080
open
where all pixels again
close
say == nearly outside, and then the desk gets smaller
open
move 1010 420 900 610
resolution 800 600
where 800 x 600, still open
open
where the sign beside the clock
close
resolution 1920 1080
open
where all pixels again
close
say == maximised, and then the desk gets smaller
open
show 3
resolution 1024 768
where with fewer pixels
close
file
resolution 1920 1080
open
where all pixels again
show 9
where made small
close
say == maximised and minimised, and then the desk gets smaller
open
move 1000 420 900 610
show 3
show 6
resolution 1024 768
open
where the sign beside the clock
show 9
where made small
close
file
resolution 1920 1080
open
where all pixels again
close
E
for n in 10; do PROBE_SCRIPT="$(pwd -W)/s/$n.txt" PROBE_FOLDER="$(pwd -W)/data" PROBE_OUT="$(pwd -W)/out/probe-$n.txt" timeout 100 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevProbe" 2>&1 | grep -E "Passed!|Failed!|error" | head -3; cat out/probe-$n.txt; done
