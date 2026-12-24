set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -p:IlcGenerateMapFile=true -p:IlcGenerateMstatFile=true 2>&1 | grep -E "error|warning" | head; find src/Wsr.App/obj -name "*.map*" -o -name "*.mstat" | xargs ls -la; mkdir -p out/map; find src/Wsr.App/obj -name "*.map*" -exec cp {} out/map/ \;; find src/Wsr.App/obj -name "*.mstat" -exec cp {} out/map/ \;; rm -f out/app/*.pdb
