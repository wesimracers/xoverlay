set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -p:SourceRevisionId=e44a8f6ac9556ec8a0c774a8c9e6eae9c2a7f349 -o out/app 2>&1 | grep -E "error|warn|->" | tail -8; test ${PIPESTATUS[0]} -eq 0; cat LICENSE src/Wsr.Core/Assets/Licences.txt > out/app/licences.txt; ls -la out/app; sha256sum out/app/wesimracers.exe; mkdir -p try; ./out/app/wesimracers.exe --check try > try/said.txt 2>&1; echo "check ended with $?"; cat try/said.txt | head -20; ls try
