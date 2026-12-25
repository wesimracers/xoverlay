set -o pipefail
mkdir -p out
dotnet build --nologo -v q 2>&1 | grep -E "error|warning|rror\(s\)|arning\(s\)" | sort -u | cut -c1-300 | tail -40; export WSR_ORDERS=300; timeout 1250 dotnet test tests/Wsr.Engineer.Tests --no-build --nologo --filter "FullyQualifiedName~StopVoiceTests.Whatever" --logger "console;verbosity=normal" 2>&1 | grep -vE "\[xUnit|^   at " | cut -c1-500 | tail -90
