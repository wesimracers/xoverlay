set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E 'error|rror.s.' | sort -u | head -5
dotnet test tests/Wsr.App.Tests -c Release --no-build --logger 'console;verbosity=minimal' --filter 'FullyQualifiedName~BackupService|FullyQualifiedName~ScriptWindows' 2>&1 | tail -60
dotnet test tests/Wsr.Core.Tests -c Release --logger 'console;verbosity=minimal' --filter 'FullyQualifiedName~Backup|FullyQualifiedName~Script' 2>&1 | tail -30
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|warn|->' | tail -5
powershell -NoProfile -ExecutionPolicy Bypass -File tools/shuts-down.ps1 -App out/app/wesimracers.exe -Out ../end; echo "the script ended with $?"; rm -rf out/app
