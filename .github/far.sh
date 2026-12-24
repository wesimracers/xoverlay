set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release --nologo -v q 2>&1 | grep -E "error|warn|Elapsed" | sort -u | head -20; ls *.sln*; dotnet test tests/Wsr.Engineer.Tests -c Release --no-build --nologo -v q 2>&1 | grep -E "Failed |Passed!|Failed!" | sort | uniq -c | sort -rn | head -40
