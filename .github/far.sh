set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -v q 2>&1 | grep -E "error|warning" | sort -u | head; dotnet build tools/Wsr.Pretender -c Release -v q 2>&1 | grep -E "error|rror\(s\)" | sort -u; G=$(dirname $(find tools/Wsr.Pretender/bin/Release -name Wsr.Pretender.exe | head -1)); powershell -File tools/look.ps1 -App out/app/wesimracers.exe -Game $G -Out out/look; powershell -File tools/look.ps1 -App out/app/wesimracers.exe -Game $G -Out out/look -Kind lmu -Program "Le Mans Ultimate"; rm -rf out/app
