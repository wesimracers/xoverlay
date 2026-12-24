set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u | head -30
for p in Wsr.Core.Tests Wsr.Engineer.Tests Wsr.App.Tests; do dotnet test tests/$p -c Release --nologo --no-build --logger "console;verbosity=minimal"; done 2>&1 | grep -vE "^\s*$|MethodBaseInvoker" | cut -c1-500 | tail -60
dotnet publish src/Wsr.App -c Release -o out/app 2>&1 | grep -E "warning|error" | sort -u | head; ls -l out/app | head -5; ./out/app/wesimracers.exe --hello; echo "hello: $?"; rm -rf out/app; true
