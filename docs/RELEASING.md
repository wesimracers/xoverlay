# Releasing a version

You need Windows, the .NET SDK (`winget install Microsoft.DotNet.SDK.10`) and this repository on your own PC. Type the commands in its folder.

**Once:** `dotnet run --project tools/Wsr.Sign -- new-key E:\` makes your key, and a spare one on a USB stick (here E:). Commit `update-keys.txt`. Keys and password stay with you: the apps install only what they have signed.

**Once, for the backup to Google Drive:** Google wants to know which app asks. In the [Google Cloud console](https://console.cloud.google.com) make a project, switch on the *Google Drive API*, fill in the consent screen (*External*, the only right it needs is `drive.file`, then *In production*: with *Testing* every sign-in ends after seven days) and create a client of the kind *Desktop app*. Then put `id|secret` of it into the repository secret `GOOGLE_CLIENT` (Settings, Secrets and variables, Actions). It never goes into the source: Google forbids that. Without it everybody can still use a client of his own, or a folder.

**With every version** the program goes into the repository too: the newest one is `dist/wesimracers.exe`, built from a commit that is on GitHub, with `BUILD.txt` beside it. The one before moves to `versions/<number>`, with a line in `versions/README.md`.

1. Set `<Version>` in `Directory.Build.props`, write what is new into `docs/CHANGES.md`, merge to main.
2. On GitHub: Actions, release, Run workflow. It builds, runs all tests and makes a draft that only you can see.
3. Download `wesimracers.exe` from the draft and drive a race with it.
4. `dotnet run --project tools/Wsr.Sign -- sign C:\Users\you\Downloads\wesimracers.exe` writes `update.txt` beside it.
5. Put this file into the draft too and publish it. `dotnet run --project tools/Wsr.Sign -- look` shows what the apps see now.

**A version is bad:** mark the one before as the latest release on GitHub, and nobody is offered the bad one any more. **Once a year** sign the newest version again and exchange `update.txt`, because a signature is valid for a year.
