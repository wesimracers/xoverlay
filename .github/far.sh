set -o pipefail
mkdir -p out
export WSR_WORKSHOP=$GITHUB_SHA WSR_WORKSHOP_BEFORE=079fc7b8e07d59863c6abcc013665b527a00c2bd; dotnet test tests/Wsr.App.Tests -c Release --nologo --logger "console;verbosity=detailed" -p:RunAnalyzers=false --filter "FullyQualifiedName~What_he_has_changed_is_in_the_next" 2>&1 | grep -vE "warning|->" | tail -40
