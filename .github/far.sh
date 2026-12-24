set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sed -E "s/ \[.*//" | sort -u | head -70; dotnet publish tools/Wsr.Lab -c Release -v q -o out/lab >/dev/null 2>&1; for s in iracing lmu busy gt3 drying rain trouble; do dotnet out/lab/Wsr.Lab.dll engineer scene=$s  > out/$s.txt 2>&1 & done; wait; for s in iracing lmu busy gt3 drying rain trouble; do echo "== $s"; tail -4 out/$s.txt; done
