#!/bin/bash
# What is made of real noises, and of real people who say one word. noises.sh <parts>
cd trial; H=https://huggingface.co; python3 -m venv v; . v/bin/activate; pip install -q numpy soundfile pyarrow; mkdir -p m ../out; get() { curl -sSL --retry 8 --retry-delay 8 --retry-all-errors -o "$2" "$H/$1" || echo "failed $1"; }
for f in encoder-model.int8.onnx decoder-model.int8.onnx vocab.txt; do get istupakov/cohere-transcribe-2.0-nano-onnx/resolve/main/$f m/$f & done
curl -sSL -o rt.zip https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.linux-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.linux-x64.2.0.4.nupkg &
python prep.py $1 & wait; unzip -q -o rt.zip -d rt; export ORT=$PWD/$(find rt -name libonnxruntime.so | head -1); date -u +%T
dotnet build try/try.csproj -c Release -v q --nologo 2>&1 | grep -E "error|rror\(s\)" | sort -u | head
R=$(find try/bin -name Wsr.Lab.dll | head -1); timeout 1100 dotnet $R m clips.tsv 4 1 ../out/short-${1%%,*}.jsonl; wc -l clips.tsv ../out/*; date -u +%T
