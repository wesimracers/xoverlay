set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; ls tools/Wsr.Lab/bin/Release/net10.0/*.dll | head
$L pages out/pages; $L views out/views; $L tables out/tables; $L cockpit out/cockpit.png; $L screen out/screen.png; $L chat out/chat.png
