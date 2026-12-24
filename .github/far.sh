set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; export WSR_OUT=$PWD/out; dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger "console;verbosity=normal" --filter "FullyQualifiedName~Fact" 2>&1 | grep -E "error|^ +Failed |Passed:|Failed:|^ +(Assert|System)" -A1 | cut -c1-600 | head -40; dotnet publish tools/Wsr.Lab -c Release -p:RunAnalyzers=false -o out/lab --nologo -v q 2>&1 | grep -E "error|warn" | head
