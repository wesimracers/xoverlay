# Cloud development setup

Snapshot of the live working files taken 2026-12-23. It includes changes from December 2026 (`core.py`, `standings.py`, `driver_info.py`, `lap_review.py`, `lap_review_ui.py`, `manager.py` and their tests) made after the 2026-10-14 publication described in `REPOSITORY.md`.

## Environment

- Use a **Windows x64** cloud machine or CI runner with Python 3.12, .NET Framework 4.8 (x64 `csc.exe`) and Windows PowerShell 5.1.
- The full build cannot run on Linux: it uses `csc.exe` and produces a Windows executable. The app also uses Windows APIs (DPAPI, registry, services). Editing works anywhere; the test suite has not been tried on Linux.
- Live telemetry needs iRacing running on the same Windows PC, so final in-game checks stay local.

## Install, test, build

```powershell
py -3.12 -m venv .venv
.venv\Scripts\python.exe -m pip install -r main\requirements.txt
$env:QT_QPA_PLATFORM='offscreen'
.venv\Scripts\python.exe -m unittest discover -s tests -p 'test_*.py'
.venv\Scripts\python.exe tools\build_protection_release.py --stage build-staging-portable
```

Output: `build-staging-portable\release\OverlayApp.exe`.

## Not included

- Git history (`.git`).
- Personal settings and runtime data: `overlay.json`, `database.json`, `blacklist.json`, `race_review_state.json`, logs. A fresh run uses `main/factory-overlay.json`.
- Compiled helpers and `setup-manifest.json`: the build regenerates them.
- Old builds, backups, historical versions, research and third-party overlay checkouts.

Read `main/AGENTS.md` before changing interface text (English only).
