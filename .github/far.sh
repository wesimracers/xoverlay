set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sed -E "s/ \[.*//" | sort -u | head -70; dotnet publish tools/Wsr.Lab -c Release -v q -o out/lab >/dev/null 2>&1; time dotnet out/lab/Wsr.Lab.dll engineer scene=iracing minutes=60 > out/iracing.txt 2>&1; tail -5 out/iracing.txt
