set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -v m 2>&1 | grep -v "^\s*at System\|^\s*at Xunit\|->\|Restored\|Determining\|^\[xUnit" | tail -60; dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning|rror\(s\)|wesimracers.exe" | sort -u | tail; out/app/wesimracers.exe --check out/check; echo "check $?"; ls -la out/app | head; rm -rf out/app
