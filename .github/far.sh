set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release --nologo -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|Warn|Elapsed" | sort -u | head -20; dotnet run --project tools/Wsr.Lab -c Release --no-build -- exam > out/exam.txt 2>&1
