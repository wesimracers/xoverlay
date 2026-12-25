set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -v "^\s*at " | head -150; for s in 860x560 1180x820; do dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll pages out/$s size=$s | tail -2; done; cd out; for s in 860x560 1180x820; do ls $s | grep -v -E "setup|general|quiet|help-report|home" | sed "s#^#$s/#" | xargs rm -f; done
