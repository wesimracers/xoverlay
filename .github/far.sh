set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -20
WSR_RACE_SECONDS=80 dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --filter "FullyQualifiedName~Engineer" --logger "console;verbosity=detailed" 2>&1 | grep -vE "^\s*$|xUnit.net|MethodBaseInvoker" | cut -c1-400 | head -150
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "warning IL|error" | sort -u | head
mkdir -p out/data; echo "{\"general\":{\"firstRunDone\":true,\"startHidden\":true},\"engineer\":{\"on\":true,\"warningAccepted\":1,\"talkLevel\":\"Talkative\"}}" > out/data/settings.json
(cd out && ./app/wesimracers.exe --data "$(cygpath -w $PWD/data)" --demo --no-sound --background & echo started)
sleep 170; tasklist | grep -i wesimracers; cat out/data/logs/*.log | cut -c1-300 | tail -70; taskkill //IM wesimracers.exe //F; rm -rf out/app; true
