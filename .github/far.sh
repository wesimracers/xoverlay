set -o pipefail
mkdir -p out
powershell -NoProfile -ExecutionPolicy Bypass -File tools/probe-toast.ps1
