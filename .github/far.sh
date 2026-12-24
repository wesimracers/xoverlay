set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E 'error|warning|rror\(s\)' | sort -u | head -40; for t in Core Engineer; do dotnet test tests/Wsr.$t.Tests -c Release --nologo -v q --no-build --logger 'console;verbosity=normal' 2>&1 | grep -avE 'Rgba.ToString|Broken pipe|^\s*$|^\s+Passed |\[xUnit.net|Stack Trace|System\.|InvokeStub|Results File' | cut -c1-500 | head -120; done
