set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"
for s in busy lmu rf2 drying rain dry; do for t in 900 2300 3450; do echo "######## $s $t"; $L ask "how much fuel?" "how much energy do I have?" "when do we stop?" "what runs out first?" "where do I come out?" "how many incident points?" "how many laps to go?" "gap to the leader?" "gap ahead?" "gap behind?" "what's my position?" "how are my tyres?" "will it rain?" "what's the weather?" "last lap?" "best lap?" "any damage?" "where am I losing time?" "am I losing time to the target?" "what was that?" "what did I miss?" "who is ahead?" "who is behind?" "how does the target take turn five?" "how much is a stop?" "do I have to save fuel?" "can I skip a stop?" "is this the last lap?" "do we box this lap?" "remind me in three laps" "tell me when the car behind is within two seconds" scene=$s time=$t 2>&1 | grep -vE "without a brain|There is no brain here|^$" | sed 's/^ *[0-9.]* s  //'; done; done
$L picture scene=lmu time=2300 show=picture,calls > out/lmu-2300.txt
$L picture scene=busy time=2300 show=picture,calls > out/busy-2300.txt
$L picture scene=rf2 time=2300 show=picture,calls > out/rf2-2300.txt
