set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -o out/lab -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u; mkdir -p out/gen
L=out/lab/Wsr.Lab
for s in busy drying rain lmu iracing gt3; do for v in talkative normal; do $L engineer scene=$s level=$v lang=en character=calmpro numbers=yes > out/gen/eng-$s-$v-en-calmpro.txt 2>&1; done; done
for l in pt-BR es-ES; do $L engineer scene=drying level=talkative lang=$l character=toughcoach numbers=yes > out/gen/eng-drying-talkative-$l-toughcoach.txt 2>&1; done
for l in en pt-BR pt-PT es-ES es-419; do $L exam lang=$l show=all > out/gen/exam-$l.txt 2>&1; done; ls out/gen | wc -l
