set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|->|rror\(s\)" | sort -u | tail -5; ls -la out/app | head; ./out/app/wesimracers.exe --check out/check; echo "exit $?"; ls -la out/check | head -30; rm -rf out/app
