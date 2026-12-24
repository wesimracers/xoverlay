set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sed -E "s/ \[.*//" | sort -u | head -70; dotnet publish tools/Wsr.Lab -c Release -v q -o out/lab >/dev/null 2>&1; [ -f out/lab/Wsr.Lab.dll ] || exit 0; dotnet out/lab/Wsr.Lab.dll engineer scene=trouble why=yes > out/trouble.txt 2>&1 &  dotnet out/lab/Wsr.Lab.dll engineer scene=trouble level=talkative > out/talkative.txt 2>&1 &  wait; for f in out/*.txt; do echo "== $f"; tail -4 $f; done
