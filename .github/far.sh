set -o pipefail
mkdir -p out
mkdir -p work/ears work/better-ears sounds
get() { curl -sSL --retry 8 --retry-all-errors --retry-delay 15 -o "$2" "https://huggingface.co/$1" || echo "failed $1"; }
N=istupakov/cohere-transcribe-2.0-nano-onnx/resolve/f9ea5867af8688f80787dc1eac46125de7d4d30b; for f in vocab.txt decoder-model.int8.onnx encoder-model.int8.onnx; do get $N/$f work/better-ears/$f & done
O=csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0; for f in tokens.txt joiner.int8.onnx decoder.int8.onnx encoder.int8.onnx; do get $O/$f work/ears/$f & done
curl -sSL -o e.zip https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg &
dotnet publish src/Wsr.App -c Release -o app -v q 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u; wait
python -c "import zipfile; z=zipfile.ZipFile('e.zip'); [open('work/ears/'+n.split('/')[-1],'wb').write(z.read(n)) for n in z.namelist() if n.startswith('runtimes/win-x64/native/')]"; cp work/ears/onnxruntime.dll work/better-ears/
echo '{"engineer":{"on":true,"language":"en"}}' > work/settings.json
powershell -NoProfile -Command "Add-Type -AssemblyName System.Speech; \$v = New-Object System.Speech.Synthesis.SpeechSynthesizer; \$f = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, Sixteen, Mono; \$n = 0; foreach (\$t in 'How is my fuel?', 'Should I stop now or stay out?') { \$n++; \$v.SetOutputToWaveFile((Join-Path \$PWD \"sounds/\$n.wav\"), \$f); \$v.Speak(\$t) }; \$v.Dispose()"
echo both; app/wesimracers.exe --hear sounds --data work; echo ended with $?; head -4 sounds/heard.md sounds/heard-former.md
mv work/better-ears work/away; rm -f sounds/heard*; echo only the former ones; app/wesimracers.exe --hear sounds --data work; echo ended with $?; head -4 sounds/heard.md; ls sounds
echo a folder that is a file; echo x > afile; app/wesimracers.exe --talk afile; echo ended with $?
echo a limit nobody understands; app/wesimracers.exe --talk trial cents=fifty; echo ended with $?; rm -rf app
