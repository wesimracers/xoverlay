set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "error|warning" | sort -u
for p in Wsr.Pretender Wsr.Strangers Wsr.BadEvening; do dotnet build tools/$p -c Release -v q --nologo -p:RunAnalyzers=false 2>&1 | grep -E " error |rror\(s\)" | sort -u; done
printf 'create vdisk file="D:\\small.vhdx" maximum=4096 type=expandable\nattach vdisk\ncreate partition primary\nformat fs=ntfs quick label=small\nassign letter=R\n' > vd.txt
ls "/c/Program Files (x86)/Windows Kits/10/Debuggers/x64/" 2>/dev/null | head -5
diskpart //s vd.txt | tail -3
IFS=- read sim seed <<< "$CASE"
bin=bin/Release/net10.0-windows/win-x64
tools/Wsr.BadEvening/$bin/Wsr.BadEvening.exe app=out/app/wesimracers.exe game=tools/Wsr.Pretender/$bin stranger=tools/Wsr.Strangers/$bin/Wsr.Strangers.exe data=R:/data out=out/evening sim=$sim seed=$seed minutes=315 only=kill-game,next-race,freeze-game,sleep,app-stands,screen,scale,popup,other-desktop,clock,commands,settings,memory,explorer,dwm calm=60..240; code=$?
mkdir -p out/data; cp -r R:/data/logs R:/data/settings.json R:/data/crash.json out/data/ 2>/dev/null; find R:/data -type f | head -100 > out/data/files.txt
rm -rf out/app
exit $code
