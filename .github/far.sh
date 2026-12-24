set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --filter "FullyQualifiedName~ViewsHost" 2>&1 | grep -vE "^\s+at (Xunit|System|Microsoft)|^$" | cut -c1-600 | tail -40
