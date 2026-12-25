set -o pipefail
mkdir -p out
dotnet build tools/Wsr.LongRace -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; IFS=- read sim cars <<< "$CASE"; mkdir -p out; tools/Wsr.LongRace/bin/Release/net10.0/Wsr.LongRace sim=$sim cars=$cars hours=24 | tee out/$CASE.txt
