set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head
PROBE_OUT="$(pwd -W)/out/chat.txt" timeout 240 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevChat|FullyQualifiedName~WindowPlaceTests" 2>&1 | grep -vE "^\s+at |^$" | head -40
cat out/chat.txt
mkdir -p s
cat > s/11.txt <<'E'
say == 11. a small screen, and once more fewer pixels
resolution 800 600
forget
open
where first start on a small screen
close
file
write {"places":[{"screen":"a monitor that is not here","x":10,"y":10,"width":1180,"height":820,"scale":1,"maximised":false,"seen":549000}]}
resolution 640 480
open
where on a still smaller one
close
file
resolution 1920 1080
open
where all pixels
move 1000 400 900 610
resolution 1280 720
where pushed by Windows
end
file
resolution 1920 1080
open
where all pixels again
close
E
PROBE_SCRIPT="$(pwd -W)/s/11.txt" PROBE_FOLDER="$(pwd -W)/data" PROBE_OUT="$(pwd -W)/out/probe-11.txt" timeout 100 dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~RevProbe" 2>&1 | grep -E "Passed!|Failed!|error" | head -3; cat out/probe-11.txt
