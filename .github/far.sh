set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~TemporaryTests" 2>&1 | tail -15
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName!~TemporaryTests" 2>&1 | tail -30
powershell -NoProfile -Command "\$p=[IO.Path]::Combine(\"C:\\x\\setups\",\"//127.0.0.1/C\$/Windows\"); \$d=New-Object IO.DirectoryInfo \$p; \$d.FullName; \$d.Exists"
