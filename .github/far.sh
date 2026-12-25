set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q -p:RunAnalyzers=false -o out/lab 2>&1 | grep -E 'error|rror\(s\)' | sort -u
L=$PWD/out/lab/Wsr.Lab; O=$PWD/out
ls -la $L
jobs=$(mktemp)
for l in en pt-BR pt-PT es-ES es-419; do for s in 1 2 3 4 5 6; do echo "$L say lang=$l set=$s > $O/say-$l-$s.txt 2>&1"; done; echo "$L say call=values > $O/values.txt 2>&1"; done > $jobs
for s in iracing lmu busy gt3 drying rain; do for v in quiet normal talkative; do echo "$L engineer scene=$s minutes=60 level=$v lang=en > $O/eng-$s-$v-en-calmpro.txt 2>&1"; done; done >> $jobs
for l in en pt-BR pt-PT es-ES es-419; do for c in calmpro motivator toughcoach; do echo "$L engineer scene=trouble level=talkative lang=$l character=$c > $O/eng-trouble-talkative-$l-$c.txt 2>&1"; done; done >> $jobs
for l in pt-BR pt-PT es-ES es-419; do for s in busy drying rain lmu; do echo "$L engineer scene=$s minutes=60 level=talkative lang=$l > $O/eng-$s-talkative-$l-calmpro.txt 2>&1"; done; done >> $jobs
for l in en pt-BR pt-PT es-ES es-419; do for k in practice qualifying; do echo "$L engineer scene=busy session=$k minutes=30 level=talkative lang=$l > $O/eng-$k-$l.txt 2>&1"; done; done >> $jobs
for l in en pt-BR pt-PT es-ES es-419; do echo "$L garage lang=$l > $O/garage-$l.txt 2>&1"; echo "$L exam lang=$l show=all > $O/exam-$l.txt 2>&1"; done >> $jobs
sort -u $jobs | shuf | xargs -P 4 -I{} bash -c '{}'
wc -c out/*.txt | tail -1
rm -rf out/lab/runtimes
