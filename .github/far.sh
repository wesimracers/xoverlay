set -o pipefail
mkdir -p out

dotnet publish tools/Perf -c Release -r linux-x64 -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false -o perf-aot -v q --nologo 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
export PROBE_CPU=1
nproc; grep -m1 "model name" /proc/cpuinfo
for one in "ir64 cars=64 sim=IRacing" "ir128 cars=128 sim=IRacing" "lmu64 cars=64 sim=LeMansUltimate" "rf128 cars=128 sim=RFactor2"; do set -- $one; perf-aot/Wsr.Lab perf cars=${2#cars=} sim=${3#sim=} minutes=6 folder=$PWD/tmp-$1 > out/$1.txt 2>&1; grep "^====" out/$1.txt; done
true
