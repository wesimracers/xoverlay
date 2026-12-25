#!/bin/bash
# The free ears in the finished program on real Windows, from the button on the page to the end of the app.
mkdir -p voices && cd voices; cp ../trial/speak.py ../trial/sayhear.py .
python -m pip -q install sherpa-onnx==1.13.8 numpy 2>&1 | tail -1
mkdir -p tts && cd tts && for v in en_US-kristin-medium pt_BR-faber-medium es_ES-davefx-medium; do curl -sSL --retry 5 -o $v.tar.bz2 https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-piper-$v.tar.bz2 && tar xjf $v.tar.bz2 && rm $v.tar.bz2; done; cd ..
PYTHONIOENCODING=utf8 python speak.py sayhear.py 2>&1 | grep -v '^$' | tail -30
cd ..
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u
echo program size $(stat -c %s out/app/wesimracers.exe)
dotnet build tools/Wsr.Pretender -c Release 2>&1 | grep -E 'error|rror\(s\)' | sort -u
powershell -ExecutionPolicy Bypass -File tools/free-ears.ps1 -App out/app/wesimracers.exe -Game tools/Wsr.Pretender/bin/Release/net10.0-windows/win-x64 -Spoken voices/spoken -Out out/ears 2>&1; echo the script has ended with $?
taskkill //F //IM wesimracers.exe > /dev/null 2>&1; taskkill //F //IM iRacingSim64DX11.exe > /dev/null 2>&1; sleep 3; rm -rf out/ears/Meus*/better-ears out/app
for f in out/ears/Meus*/logs/*.log; do cp "$f" out/ears/; done; rm -rf out/ears/Meus*
