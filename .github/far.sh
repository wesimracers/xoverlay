set -o pipefail
mkdir -p out

mkdir -p out/r
echo "PROBLEM  an old one" > /dev/null
powershell -ExecutionPolicy Bypass -File tools/build-here.ps1 -Commit 079fc7b8e07d59863c6abcc013665b527a00c2bd -Root "$(cygpath -w $PWD/out/r)" -BuildOnly 2>&1 | tail -20
S=079fc7b8
echo "--- a program that dies in the middle of its check"
mkdir -p out/r/builds/$S-check && echo "OK       from before" > out/r/builds/$S-check/check.txt
rm -rf out/r
