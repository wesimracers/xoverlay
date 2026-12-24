set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -40
dotnet test tests/Wsr.App.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~Review|FullyQualifiedName~EdgesWindow" 2>&1 | grep -v "^\s*at \|\[PASS\]" | head -80
