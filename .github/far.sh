set -o pipefail
mkdir -p out
for d in . v-was v-base; do (cd $d; dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u | head -3); done
for r in 1 2; do for d in v-base . v-was; do echo "== $d $r" >> out/three.txt; (cd $d; GITHUB_WORKSPACE=$PWD/tmp$r dotnet test tests/Wsr.App.Tests -c Release --no-build --nologo -v q --filter "FullyQualifiedName~MapMeasure" 2>&1 | grep -E "Failed!|Exception" | head -5; cat tmp$r/out/map-measure.txt) >> out/three.txt; done; done; cat out/three.txt
