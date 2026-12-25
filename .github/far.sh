set -o pipefail
mkdir -p out

dotnet publish tools/Perf -c Release -r linux-x64 -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false -o perf-aot -v q --nologo 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
export PROBE_CPU=1
for one in "p19 19 0" "p19glass 19 1" "p38 38 0" "p38glass 38 1"; do set -- $one; PERF_PIXELS=$2 PERF_GLASS=$3 perf-aot/Wsr.Lab perf cars=64 sim=IRacing minutes=3 folder=$PWD/tmp-$1 > out/$1.txt 2>&1; echo "$1: $(grep "^====" out/$1.txt)"; grep "^steps" out/$1.txt; done
true
