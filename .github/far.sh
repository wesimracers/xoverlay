set -o pipefail
mkdir -p out
dotnet build wesimracers.slnx -c Release -v q --nologo 2>&1 | grep -E "error|warning|rror\(s\)" | sort -u
dotnet test tests/Wsr.Core.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build --filter "FullyQualifiedName~QuietTests|FullyQualifiedName~UpdateDoctorTests|FullyQualifiedName~IRacingTextTests" 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:" | cut -c1-260
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo --logger "console;verbosity=normal" --no-build --filter "FullyQualifiedName~FactsPictureTests" 2>&1 | grep -E "\[FAIL\]|^Total|Passed:|Failed:" | cut -c1-260
true
