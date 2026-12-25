set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head
dotnet publish src/Wsr.App -c Release -v q --nologo -p:RunAnalyzers=false -o out/app 2>&1 | grep -E " error |warning" | sort -u | head -5
mkdir -p s
cat > s/7.txt <<'E'
say == 7. the finished program
resolution 1920 1080
app start
where first start
move 200 150 900 610
where moved
file
app quit
file
app start
where started again
app x
where closed with the cross
app sign
where from the sign beside the clock
move 260 190 940 640
app sign
where the sign once more while it is open
show 6
app sign
where the sign while it is minimised
show 3
where maximised
app quit
app start
where started again, it was maximised
app sign
where the sign once more
show 9
where made small
show 3
app x
app sign
where maximised from the sign
app quit
app start max
where a link that says maximised, it was maximised
show 9
app quit
app start max
where a link that says maximised, it was small
app quit
app start min
where a link that says minimised
app sign
where the sign
app quit
say == Windows shuts down
app start
move 333 222 900 610
where before
app windows-ends
app start
where after Windows has started again
app quit
say == another program asks it to close
app start
move 100 80 900 610
app asked-to-close
app start background
where in the background
app sign
where after that, from the sign
app again
where started a second time while it runs
app quit
app start background
app quit
app start
where after a start without a window
app log
app quit
file
E
cat > s/12.txt <<'E'
say == 12. the finished program, and a desk that changes while its window is open
resolution 1920 1080
app start
move 1000 400 900 610
where before
resolution 1024 768
where pushed by Windows
app quit
file
resolution 1920 1080
app start
where all pixels again
resolution 1024 768
move 60 40 900 610
where moved by himself
app quit
resolution 1920 1080
app start
where that counts
move 1000 400 900 610
show 3
app quit
resolution 1024 768
app start
where maximised with fewer pixels
app quit
resolution 1920 1080
app start
show 9
where made small with all pixels
move 1000 400 900 610
scale 2
where with another scale
app quit
scale 0
app start
where the old scale
app windows-ends
app start background
app sign
where from the sign after Windows has started again
app log
app quit
E
for n in 7 12; do PROBE_APP="$(pwd -W)/out/app/wesimracers.exe" PROBE_SCRIPT="$(pwd -W)/s/$n.txt" PROBE_FOLDER="$(pwd -W)/data$n" PROBE_OUT="$(pwd -W)/out/probe-$n.txt" timeout 240 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevProbe" 2>&1 | grep -E "Passed!|Failed!|error" | head -3; cat out/probe-$n.txt; done
rm -rf out/app
