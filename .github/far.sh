set -o pipefail
mkdir -p out
export WSR_EVENINGS=250
dotnet test tests/Wsr.Engineer.Tests -c Release --nologo -v q -p:RunAnalyzers=false --logger 'console;verbosity=normal' --filter 'FullyQualifiedName~Whatever_a_driver' 2>&1 | grep -v '^\s*at \|^$\|xUnit.net' | cut -c1-500
