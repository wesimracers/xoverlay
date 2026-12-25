set -o pipefail
mkdir -p out
pwsh -File try-hid.ps1; true
