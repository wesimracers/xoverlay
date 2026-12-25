#!/bin/bash
# Both trials with the finished program: his former and his better ears hear the same sounds, and he is asked without a login.
mkdir -p voices && cd voices; cp ../trial/speak.py ../trial/sayhear.py .
python -m pip -q install sherpa-onnx==1.13.8 numpy 2>&1 | tail -1
mkdir -p tts && cd tts && for v in en_US-kristin-medium pt_BR-faber-medium es_ES-davefx-medium; do curl -sSL --retry 5 -o $v.tar.bz2 https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-piper-$v.tar.bz2 && tar xjf $v.tar.bz2 && rm $v.tar.bz2; done; cd ..
PYTHONIOENCODING=utf8 python speak.py sayhear.py 2>&1 | grep -v '^$' | tail -30; cd ..
D=$PWD/work; mkdir -p $D/ears $D/better-ears; get() { curl -sSL --retry 8 --retry-all-errors --retry-delay 15 -o "$2" "https://huggingface.co/$1" || echo "failed $1"; }
O=csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0; for f in tokens.txt joiner.int8.onnx decoder.int8.onnx encoder.int8.onnx; do get $O/$f $D/ears/$f & done
N=istupakov/cohere-transcribe-2.0-nano-onnx/resolve/f9ea5867af8688f80787dc1eac46125de7d4d30b; for f in vocab.txt decoder-model.int8.onnx encoder-model.int8.onnx; do get $N/$f $D/better-ears/$f & done
curl -sSL -o e.zip https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg & 
dotnet publish src/Wsr.App -c Release -o app 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u; wait
python -c "import zipfile; z=zipfile.ZipFile('e.zip'); [open('work/ears/'+n.split('/')[-1],'wb').write(z.read(n)) for n in z.namelist() if n.startswith('runtimes/win-x64/native/')]"; cp $D/ears/onnxruntime.dll $D/better-ears/; ls -la $D/ears $D/better-ears
W=$(cygpath -w $D); for l in en pt-BR es-ES; do mkdir -p out/$l; cp voices/spoken/$l/*.wav out/$l/; done
for l in en pt-BR es-ES; do
  echo "{\"general\":{\"firstRunDone\":true},\"engineer\":{\"on\":true,\"warningAccepted\":1,\"language\":\"$l\"}}" > $D/settings.json
  date +%T; app/wesimracers.exe --hear "$(cygpath -w $PWD/out/$l)" --data "$W"; echo "$l ended with $?"; cat out/$l/progress.txt | tail -3; cat out/$l/heard.md out/$l/heard-former.md
done
echo '{"general":{"firstRunDone":true},"engineer":{"on":true,"warningAccepted":1,"language":"en"}}' > $D/settings.json
date +%T; app/wesimracers.exe --talk "$(cygpath -w $PWD/out/talk)" --data "$W"; echo "talk ended with $?"; date +%T; head -40 out/talk/result.md; tail -5 out/talk/progress.txt; ls $D
rm -f out/*/*.wav
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sort -u; dotnet test tests/Wsr.App.Tests -c Release --no-build --filter "FullyQualifiedName~Ears|FullyQualifiedName~EngineerService|FullyQualifiedName~Debug|FullyQualifiedName~Install" 2>&1 | tail -30
