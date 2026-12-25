#!/bin/bash
# run.sh <part> <parts>: speaks a part of the sentences and lets four recognisers write them down.
cd trial; H=https://huggingface.co; (sudo apt-get install -y -q espeak-ng >/dev/null 2>&1; espeak-ng --version); python3 -m venv v; . v/bin/activate; pip install -q onnxruntime numpy scipy soundfile sherpa-onnx==2.0.4
mkdir -p voices/kokoro m/v3 m/ultra m/nano m/turbo ../out; get() { curl -sSL --retry 8 --retry-delay 8 --retry-all-errors -o "$2" "$H/$1" || echo "failed $1"; }
date -u +%T; for v in pt_BR-faber-medium pt_BR-cadu-medium pt_BR-jeff-medium es_ES-davefx-medium es_MX-claude-high; do for e in onnx onnx.json; do get csukuangfj/vits-piper-$v/resolve/main/$v.$e voices/$v.$e & done; done
for f in model.onnx voices.bin tokens.txt; do get csukuangfj/kokoro-multi-lang-v1_0/resolve/main/$f voices/kokoro/$f & done; wait
P=csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b; for f in encoder.int8.onnx decoder.int8.onnx joiner.int8.onnx tokens.txt bpe.vocab; do get $P-v3-int8/resolve/main/$f m/v3/$f & get $P-ultra-int8/resolve/main/$f m/ultra/$f & done
for f in cohere-encoder.int8.onnx cohere-decoder.int8.onnx tokens.txt; do get csukuangfj/sherpa-onnx-cohere-transcribe-2.0-nano-int8/resolve/main/$f m/nano/$f & done; for f in turbo-encoder.int8.onnx turbo-decoder.int8.onnx turbo-tokens.txt; do get csukuangfj/sherpa-onnx-whisper-turbo/resolve/main/$f m/turbo/$f & done; wait
date -u +%T; ls -la m/* voices | awk '{print $5,$9}' | tr '\n' ' '; echo; lscpu | grep "Model name"; nproc
python speak.py said.tsv clips $1 $(($2*2)) & python speak.py said.tsv clips $(($1+$2)) $(($2*2)); wait; date -u +%T
python real.py real
q() { grep -v -E "resampl|sample_rate|^ *$|Creating"; }
for k in v3 ultra nano; do python listen.py $k m/$k clips ../out/$k-$1.jsonl 4 2>&1 | q; date -u +%T; [ $1 = 0 ] && python listen.py $k m/$k real ../out/$k-real.jsonl 4 2>&1 | q; done
python listen.py ultra m/ultra clips ../out/ultrahot-$1.jsonl 4 1 '{"decoding_method":"modified_beam_search","max_active_paths":4,"hotwords_score":1.5,"modeling_unit":"bpe","bpe_vocab":"m/ultra/bpe.vocab","hot":"hot.json"}' 2>&1 | q; date -u +%T
(cd clips && tar czf ../../out/clips-$1.tgz *.wav list*.json)
timeout 480 python listen.py turbo m/turbo clips ../out/turbo-$1.jsonl 4 2 2>&1 | q; date -u +%T; [ $1 = 0 ] && timeout 100 python listen.py turbo m/turbo real ../out/turbo-real.jsonl 4 2>&1 | q; date -u +%T; exit 0
