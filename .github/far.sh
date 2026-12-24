set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u; dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~Small|FullyQualifiedName~Buttons|FullyQualifiedName~.Web" 2>&1 | grep -vE "^  Passed|Discover|Starting" | tail -150; mkdir -p out/b out/s; dotnet run --project tools/Wsr.Lab -c Release --no-build -- buttons out/b; dotnet run --project tools/Wsr.Lab -c Release --no-build -- buttons out/s width=860
