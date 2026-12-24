set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --logger "console;verbosity=normal" 2>&1 | grep -avE "^\s*$|^\s+Passed |\[xUnit.net|Results File" | cut -c1-400 | tail -40; dotnet publish src/Wsr.App -c Release -o pub/app 2>&1 | grep -E "error|warning|->" | cut -c1-300 | tail -20; ls -la pub/app | head; powershell -Command "\$p = Start-Process pub/app/wesimracers.exe -ArgumentList \"--bench\", \"\$pwd/out/bench\" -PassThru; if (-not \$p.WaitForExit(120000)) { \$p.Kill(); throw \"too long\" }; Get-Content out/bench/*.txt; \$p.ExitCode"
