set -o pipefail
mkdir -p out
cp src/Wsr.App/Host/AppHost.cs /tmp/AppHost.cs
sed -i 's/if (_toldOf.Length > 0) _shell.Open(_toldOf);/_shell.Open("Setup");/; s/if (_toldOf == "Setup") Service/Service/' src/Wsr.App/Host/AppHost.cs
git diff --stat
dotnet publish src/Wsr.App -c Release -v q -o out/old 2>&1 | grep -E "error|warning" | sort -u
powershell -ExecutionPolicy Bypass -File tools/zplan-window.ps1 -App out/old/wesimracers.exe -Out out/before
cp /tmp/AppHost.cs src/Wsr.App/Host/AppHost.cs; git diff --stat
dotnet publish src/Wsr.App -c Release -v q -o out/app 2>&1 | grep -E "error|warning" | sort -u
powershell -ExecutionPolicy Bypass -File tools/zplan-window.ps1 -App out/app/wesimracers.exe -Out out/after
r=$?
rm -rf out/app out/old
exit $r
