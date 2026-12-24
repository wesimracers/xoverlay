set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q 2>&1 | grep -E "error|warning" | head; dotnet out/lab/Wsr.Lab.dll bill demo:busy | tail -4
