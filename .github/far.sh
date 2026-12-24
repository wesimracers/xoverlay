set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|Warn|Elapsed" | sort -u | head -20; for s in G1 G2 G3 G4 G5 G6 C1 C2 C3 H1 H2 S1 S2 S3 S4 S5 S6 S7 S8 L1 L2; do echo "=== $s"; dotnet run --project tools/Wsr.Lab -c Release --no-build -- picture scene=$s show=picture 2>&1 | head -40; done > out/scenes.txt
