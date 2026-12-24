set -o pipefail
mkdir -p out
dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E 'error|rror\(s\)' | sort -u | head -60; dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll tables out/t scale=1.27 only=busy,garage,lmu-garage,start,grid,late,flag,pits,unknown,names,everything,rain
