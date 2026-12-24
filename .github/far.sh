set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "warning|error|rror\(s\)" | sort -u | head -10; out/app/wesimracers.exe --check out/check; echo "check says $?"; cat out/check/check.txt | cut -c1-160 | tail -8; rm -rf out/app
