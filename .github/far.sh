set -o pipefail
mkdir -p out
dotnet test tests/Wsr.Core.Tests -c Release --nologo -v q --logger "console;verbosity=normal" --filter "FullyQualifiedName~SmallDoor|FullyQualifiedName~.Web" 2>&1 | grep -vE "^  Passed|Discover|Starting" | tail -120; dotnet build tools/Wsr.Lab -c Release -v q 2>&1 | grep -E "error|warning" | sort -u | head; dotnet run --project tools/Wsr.Lab -c Release --no-build -- stream out/stream.png
