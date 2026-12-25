set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head
timeout 200 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~WindowPlaceTests|FullyQualifiedName~OverlayHostTests|FullyQualifiedName~DayOneHostTests" 2>&1 | grep -E "Passed!|Failed|error|Expected|Actual" | head -40
mkdir -p s
cat > s/1.txt <<'E'
say == 1. as it is
modes
resolution 1920 1080
screens
open
where first start
move 200 150 900 610
where moved
close
file
times 10
times 10 touch
times 10 min
open
show 3
where maximised
close
file
open
where opened maximised
close
times 10
times 10 min
open
show 9
where made small again
close
file
E
cat > s/2.txt <<'E'
say == 2. thrown to the top with the mouse: Windows maximises it
open
move 200 150 900 610
mousethread 500 165 640 0
where after the throw
show 9
where Windows itself makes it small again
move 200 150 900 610
mousethread 500 165 640 0
where after the throw
close
file
open
where opened again
show 9
where made small again after closing and opening
close
say == thrown to the left edge
open
move 200 150 900 610
mousethread 500 165 0 500
where after the throw
close
file
open
where opened again
close
times 10 touch
open
move 200 150 900 610
keys 5B 25
where Windows + left
close
open
where opened again
move 200 150 900 610
keys 5B 26
where Windows + up
close
open
where opened again
show 9
where made small
close
say == moved by the hand
open
move 200 150 900 610
mousethread 500 165 760 385
where after the hand
close
open
where opened again
close
E
cat > s/3.txt <<'E'
say == 3. the task bar goes to the top
screens
open
move 300 0 900 610
where at the upper edge
close
work 0 48 1920 1080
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
close
work 0 0 1920 1032
open
where with the bar at the bottom again
close
E
cat > s/4.txt <<'E'
say == 4. fewer pixels
forget
open
move 960 400 940 620
where at the lower right
close
file
resolution 1280 720
screens
open
where with fewer pixels
close
file
resolution 1024 768
open
where with still fewer
close
resolution 1920 1080
open
where all pixels again
close
file
say == fewer pixels while it is open
open
where before
resolution 1024 768
where Windows has done this
close
file
resolution 1920 1080
open
where all pixels again
close
say == there and back while it is open
open
move 960 400 940 620
resolution 1024 768
where in between
resolution 1920 1080
where back again
close
open
where opened again
close
say == maximised, with fewer pixels
open
show 3
close
resolution 1280 720
open
where maximised with fewer pixels
show 9
where made small there
close
file
resolution 1920 1080
open
where all pixels again
close
E
cat > s/5.txt <<'E'
say == 5. another scale
forget
open
move 200 100 900 610
where at 100 %
close
scale 1
screens
open
where at the next scale
close
file
scale 2
screens
open
where at the one after
move 100 60 1300 880
close
times 10 touch
file
scale 0
open
where at 100 % again
close
file
say == while it is open
open
move 200 100 900 610
scale 2
where after the change while open
close
file
times 10
scale 0
open
where at 100 % again
close
file
say == there and back while it is open
open
move 200 100 900 610
scale 2
where in between
scale 0
where back again
close
open
where opened again
close
E
cat > s/6.txt <<'E'
say == 6. files
write {"places":[{"screen":"a monitor that is not here","x":5000,"y":-3000,"width":900,"height":610,"scale":1,"maximised":true,"seen":549000}]}
open
where from a monitor that is not here, maximised
show 9
where made small
close
write {"places":[{"screen":"a monitor that is not here","x":-2000,"y":100,"width":1200,"height":900,"scale":1.5,"seen":1080000}]}
open
where from a finer monitor that is not here
close
file
write {"places":[{"screen
open
where from a broken file
close
file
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
for n in 1 2 3 4 5 6 9 10; do PROBE_SCRIPT="$(pwd -W)/s/$n.txt" PROBE_FOLDER="$(pwd -W)/data" PROBE_OUT="$(pwd -W)/out/probe-$n.txt" timeout 100 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevProbe" 2>&1 | grep -E "Passed!|Failed!|error" | head -3; cat out/probe-$n.txt; done
