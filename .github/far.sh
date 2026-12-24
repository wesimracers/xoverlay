set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20; for i in 1 2; do dotnet run --project tools/Wsr.Lab -c Release --no-build -- replay demo scene=iracing time=900; done; dotnet run --project tools/Wsr.Lab -c Release --no-build -- replay demo scene=lmu time=900
