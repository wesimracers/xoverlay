set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; dotnet publish tools/Wsr.Lab -c Release -p:RunAnalyzers=false -o out/lab --nologo -v q 2>&1 | grep -E "error|warn" | head; for s in busy dry drying rain lmu rf2 G2 H1 H2 L1 L2 S3 N1; do dotnet out/lab/Wsr.Lab.dll picture scene=$s show=picture > out/pic-$s.txt 2>&1; done; dotnet out/lab/Wsr.Lab.dll exam > out/exam.txt 2>&1; echo "exit $?"; wc -c out/pic-*.txt | tail -1
