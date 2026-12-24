set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|Warn|Elapsed" | sort -u | head -20; for s in G2 G3 G5 C1 C2 C3 H1 H2 S3 S7 L1 L2; do echo "=== $s"; dotnet run --project tools/Wsr.Lab -c Release --no-build -- picture scene=$s show=picture,lookups 2>&1 | head -120; done > out/scenes.txt
