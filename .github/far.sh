set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -p:SourceRevisionId=5af953e358dcb47a8a01496e08b6d1ab4f3158a9 -o out/app 2>&1 | grep -E 'error|warn|->' | tail -8; test ${PIPESTATUS[0]} -eq 0; rm -f out/app/*.pdb; cat LICENSE src/Wsr.Core/Assets/Licences.txt > out/app/licences.txt; ls -la out/app; sha256sum out/app/wesimracers.exe; mkdir -p try; ./out/app/wesimracers.exe --check try > try/said.txt 2>&1; echo "check ended with $?"; head -c 2500 try/check.txt
