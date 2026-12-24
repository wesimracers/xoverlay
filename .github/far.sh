set -o pipefail
mkdir -p out
export SAID="$(pwd -W)/said.txt"
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
echo "== as it was"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~UpdateInstall|FullyQualifiedName~Trial" --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed|^  Passed|Passed:|Failed:|Assert|Expected|Actual|Test.*line" | cut -c1-220
cat said.txt; echo
sed -i 's/directory.EnumerateDirectories("\*", SearchOption.AllDirectories)/directory.EnumerateDirectories("*", all)/; s/directory.EnumerateFiles("\*", SearchOption.AllDirectories)/directory.EnumerateFiles("*", all)/; s/^\(        \)directory.SetAccessControl(rules);/\1directory.SetAccessControl(rules);\n\1var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };/' src/Wsr.App/Host/DataHome.cs
git diff src/Wsr.App/Host/DataHome.cs | grep "^[+-]"
dotnet build tests/Wsr.App.Tests -c Release -v q -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u
echo "== without links"
dotnet test tests/Wsr.App.Tests -c Release --nologo -v q --no-build --filter "FullyQualifiedName~UpdateInstall|FullyQualifiedName~Trial" --logger "console;verbosity=normal" 2>&1 | grep -E "^  Failed|^  Passed|Passed:|Failed:|Assert|Expected|Actual|Test.*line" | cut -c1-220
cat said.txt; echo
