set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30; L="dotnet tools/Wsr.Lab/bin/Release/net10.0/Wsr.Lab.dll"; for s in busy lmu drying; do $L overlays out/$s.png scene=$s time=1500; done; $L views out only=map; $L pages out only=overlays-map,overlays-strip,first-overlays size=1180x820; for i in 1 2; do dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build 2>&1 | grep -vE "^\s+at |^$" | tail -30; done
