set -o pipefail
mkdir -p out
dotnet publish src/Wsr.App -c Release -o out/app -p:IlcGenerateMapFile=true 2>&1 | grep -E "error|warning" | sort -u | head
stat -c '%s bytes %n' out/app/wesimracers.exe
map=$(find src/Wsr.App/obj -name "*.map.xml" | head -1); ls -la "$map"
cat > size.py <<'P'
import re,sys,collections
kinds=collections.Counter(); names=collections.Counter(); big=[]
rx=re.compile(r'<(\w+) Name="([^"]*)" Length="(\d+)"')
for line in open(sys.argv[1],encoding='utf-8',errors='replace'):
    m=rx.search(line)
    if not m: continue
    k,n,l=m.group(1),m.group(2),int(m.group(3)); kinds[k]+=l; big.append((l,k,n))
    n=re.sub(r'^(__|\?\?_7|unbox_|_)+','',n)
    m2=re.match(r'((?:S_P_\w+?|System_\w+?|Wsr_Core|Wsr_Engineer|wesimracers|Wsr_App)_(?:[A-Z][A-Za-z0-9]*_){0,2})',n)
    names[m2.group(1) if m2 else re.sub(r'[^A-Za-z_].*','',n)[:30]]+=l
print('--- kinds'); [print(f'{v:>10} {k}') for k,v in kinds.most_common(25)]
print('--- names'); [print(f'{v:>10} {k}') for k,v in names.most_common(70)]
big.sort(reverse=True); print('--- largest'); [print(f'{l:>9} {k} {n[:140]}') for l,k,n in big[:60]]
P
python size.py "$map" > out/size.txt 2>&1; head -40 out/size.txt
rm -rf out/app/*.pdb
