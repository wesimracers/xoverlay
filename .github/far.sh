set -o pipefail
mkdir -p out
mkdir -p out; rm -rf out/*; export WSR_OUT=$PWD/out; dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -20; dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo -v q --logger "console;verbosity=normal" > out/log.txt 2>&1; grep -E "^ +Failed |Passed:|Failed:|Total tests|^ +(Assert|System)" -A1 out/log.txt | cut -c1-600 | head -40; dotnet run --project tools/Wsr.Lab -c Release --no-build -- picture scene=G4 show=lookups 2>/dev/null | grep "^compare_cars\|^get_car\|^get_field" | cut -c1-120
