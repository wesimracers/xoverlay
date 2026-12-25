set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u
for p in Wsr.Pretender Wsr.BrokenStart; do dotnet build tools/$p -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; done
IFS=- read sim seed <<< "$CASE"
bin=bin/Release/net10.0-windows/win-x64
tools/Wsr.BrokenStart/$bin/Wsr.BrokenStart.exe app=out/app/wesimracers.exe game=tools/Wsr.Pretender/$bin data=D:/broken out=out/starts sim=$sim seed=$seed minutes=12; code=$?
rm -rf out/app
exit $code
