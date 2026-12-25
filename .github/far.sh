set -o pipefail
mkdir -p out
dotnet build tests/Wsr.App.Tests -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build --filter "FullyQualifiedName~ViewsHost|FullyQualifiedName~UpdateInstall|FullyQualifiedName~EdgesWeb|FullyQualifiedName~EdgesWindow|FullyQualifiedName~Quiet" 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:|Error Message" -A3 | cut -c1-260 | tail -40
true
