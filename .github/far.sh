set -o pipefail
mkdir -p out
dotnet build tests/Wsr.Engineer.Tests -c Release -v q 2>&1 | grep -E " error |rror\(s\)" | sort -u; for i in 1 2 3 4 5 6 7 8 9 10; do dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --no-build --logger "console;verbosity=normal" > run.txt 2>&1; echo "round $i: $(grep -E "Passed:|Failed:" run.txt | tr "\n" " ")"; grep -A9 "Error Message" run.txt | head -24; grep "  Failed " run.txt; done
