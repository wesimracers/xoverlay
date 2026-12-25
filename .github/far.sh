set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~MemoryRecording|FullyQualifiedName~DayOneComeback" | grep -E "\[[2-9] s\]|\[[1-9][0-9] s\]|Passed!|Failed| Passed: | Failed: |error"; sed -i "s/longestEnd = 10_000/longestEnd = 2_000/" src/Wsr.Core/Recording/Recorder.cs; dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~The_recording_goes_on" | grep -E "Passed|Failed|Assert|error|Expected|Actual"
