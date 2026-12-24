set -o pipefail
mkdir -p out
dotnet publish tools/Wsr.Lab -c Release -v q -o out/lab 2>&1 | grep -E "error|rror\(s\)" | sort -u | head -40; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v m -p:RunAnalyzers=false --filter FullyQualifiedName~ReviewBill 2>&1 | grep -v "warning\|Determining\|restored\| -> " | tail -60; dotnet out/lab/Wsr.Lab.dll bill demo:busy other=all; dotnet out/lab/Wsr.Lab.dll bill demo:busy; dotnet out/lab/Wsr.Lab.dll bill demo:drying; dotnet out/lab/Wsr.Lab.dll bill demo:drying other=all
