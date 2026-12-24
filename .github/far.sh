set -o pipefail
mkdir -p out
for o in "" "-p:IlcFoldIdenticalMethodBodies=true" "-p:OptimizationPreference=Size" "-p:OptimizationPreference=Size -p:IlcFoldIdenticalMethodBodies=true"; do rm -rf src/Wsr.App/obj/Release/net10.0-windows/win-x64/native o; dotnet publish src/Wsr.App -c Release -o o $o 2>&1 | grep -E "error|warning" | head -3; echo "$(stat -c %s o/wesimracers.exe) $o"; o/wesimracers.exe --bench b & wait; cat b/*.txt | grep -iE "per update|compose|paint|private" | head -6; done
