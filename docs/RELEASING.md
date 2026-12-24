# Releasing a version

You need Windows, the .NET SDK (`winget install Microsoft.DotNet.SDK.10`) and this repository on your own PC. Type the commands in its folder.

**Once:** `dotnet run --project tools/Wsr.Sign -- new-key E:\` makes your key, and a spare one on a USB stick (here E:). Commit `update-keys.txt`. Keys and password stay with you: the apps install only what they have signed.

1. Set `<Version>` in `Directory.Build.props`, write what is new into `docs/CHANGES.md`, merge to main.
2. On GitHub: Actions, release, Run workflow. It builds, runs all tests and makes a draft that only you can see.
3. Download `wesimracers.exe` from the draft and drive a race with it.
4. `dotnet run --project tools/Wsr.Sign -- sign C:\Users\you\Downloads\wesimracers.exe` writes `update.json` and `update.json.sig` beside it.
5. Put both files into the draft and publish it. `dotnet run --project tools/Wsr.Sign -- look` shows what the apps see now.

**A version is bad:** mark the one before as the latest release on GitHub, and nobody is offered the bad one any more. **Once a year** sign the newest version again and exchange the two files, because a signature is valid for a year.
