set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; mkdir -p out; /usr/bin/time -v tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab engineer scene=$CASE minutes=1440 level=talkative > out/$CASE.txt 2> out/$CASE.err; tail -30 out/$CASE.txt; grep -E "Maximum resident|Elapsed|error" out/$CASE.err; grep -ci "error" out/$CASE.txt
