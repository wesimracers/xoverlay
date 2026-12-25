set -o pipefail
mkdir -p out

powershell -Command "Set-DisplayResolution -Width 1920 -Height 1080 -Force" || true
failed=0
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | head -20
for part in App Core Engineer; do dotnet test tests/Wsr.$part.Tests -c Release --nologo --no-build --logger "console;verbosity=minimal" 2>&1 | grep -vE "^\s*$" | tail -60 || failed=1; done
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head
ls -la out/app/wesimracers.exe
out/app/wesimracers.exe --check "$(cygpath -w $PWD/out/check)" https://github.com; echo "self-check $?"; cat out/check/check.txt
dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -5
grep -n "beside-a-game" -r .github/workflows/*.yml || true
powershell -File tools/beside-a-game.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Out out/games; echo "beside the games $?"
cat out/games/cost.txt
rm -rf out/app; find out -name "*.wsr" -delete; exit $failed

