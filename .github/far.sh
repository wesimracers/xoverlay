set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E 'error|rror\(s\)' | sed -E 's/ \[.*//' | sort -u | head -60; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --filter 'FullyQualifiedName~DirectorEvening' --logger 'console;verbosity=normal' 2>&1 | grep -vE '^\s+at (Xunit|System\.|Microsoft)|^\s*$|NETCoreApp|xUnit.net|VSTest'
