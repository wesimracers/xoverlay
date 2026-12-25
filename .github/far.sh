set -o pipefail
mkdir -p out
dotnet test tests/Wsr.App.Tests -c Release --nologo -p:RunAnalyzers=false --filter "FullyQualifiedName~Whoever_takes_it_again|FullyQualifiedName~A_class_that|FullyQualifiedName~On_two_monitors" --logger "console;verbosity=normal" 2>&1 | grep -v "^ *at System\|^ *at Xunit\|^   at \|xUnit.net\|Restored\| -> " | tail -200
