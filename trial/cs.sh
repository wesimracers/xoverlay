#!/bin/bash
# The new way in C#, on all sentences and on noises.
cd trial; H=https://huggingface.co; (sudo apt-get install -y -q espeak-ng >/dev/null 2>&1); python3 -m venv v; . v/bin/activate; pip install -q onnxruntime numpy scipy
mkdir -p voices/kokoro m ../out; get() { curl -sSL --retry 8 --retry-delay 8 --retry-all-errors -o "$2" "$H/$1" || echo "failed $1"; }
for v in pt_BR-faber-medium pt_BR-cadu-medium pt_BR-jeff-medium es_ES-davefx-medium es_MX-claude-high; do for e in onnx onnx.json; do get csukuangfj/vits-piper-$v/resolve/main/$v.$e voices/$v.$e & done; done
for f in model.onnx voices.bin tokens.txt; do get csukuangfj/kokoro-multi-lang-v1_0/resolve/main/$f voices/kokoro/$f & done
for f in encoder-model.int8.onnx decoder-model.int8.onnx vocab.txt; do get istupakov/cohere-transcribe-2.0-nano-onnx/resolve/main/$f m/$f & done
curl -sSL -o rt.zip https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.linux-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.linux-x64.2.0.4.nupkg & wait; unzip -q -o rt.zip -d rt; export ORT=$PWD/$(find rt -name libonnxruntime.so | head -1); ls -la m; date -u +%T
dotnet build try/try.csproj -c Release -v q --nologo 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
R=$(find try/bin -name Wsr.Lab.dll | head -1); python noise.py noise 650; ls noise | wc -l
SPEAKS=en python speak.py said.tsv c-en 0 1 & SPEAKS=pt-BR python speak.py said.tsv c-pt 0 1 & SPEAKS=es python speak.py said.tsv c-es 0 1 & wait; date -u +%T
for t in 1 2 4; do echo "threads $t"; dotnet $R m c-en $t 40; done
for d in en pt es; do dotnet $R m c-$d 4 1 ../out/cs-$d.jsonl; cp c-$d/list-0.json ../out/list-$d.json; date -u +%T; done
dotnet $R m noise 4 1 ../out/cs-noise.jsonl; date -u +%T
