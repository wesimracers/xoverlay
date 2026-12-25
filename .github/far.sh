set -o pipefail
mkdir -p out
sed -i "s/, except: 0)/)/" src/Wsr.App/Guard/QuietRace.cs
git diff --stat | cat
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warn|rror\(s\)|arning\(s\)" | sort -u
dotnet test tests/Wsr.App.Tests -c Release --no-build --blame-hang --blame-hang-timeout 100s --blame-hang-dump-type none --filter "FullyQualifiedName~QuietRace|FullyQualifiedName~GuardStart" --logger "console;verbosity=normal" 2>&1 | grep -v "^\s*at \|^\s*$" | tail -50 || bad=1
[ -z "$bad" ]
