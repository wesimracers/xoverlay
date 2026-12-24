set -o pipefail
mkdir -p out
mkdir -p out/s; dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; $L tables screen out/s/qhd.png; $L tables screen out/s/fhd-garage.png width=1920 height=1080 pixels=14 garage=on; $L tables screen out/s/fhd.png width=1920 height=1080 pixels=14; $L tables out/t scale=1.27 only=names,garage,rain,drying
