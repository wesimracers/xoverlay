set -o pipefail
mkdir -p out
IFS=- read sim cars <<< "$CASE"; dotnet build tools/Wsr.LongRace -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; tools/Wsr.LongRace/bin/Release/net10.0/Wsr.LongRace hours=24 cars=$cars sim=$sim hz=60
