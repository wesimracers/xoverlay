# Helping

Thank you. The easiest help is a good report: *Help and updates*, *Something went wrong?* makes one without names or keys. Read it, then open an [issue](https://github.com/wesimracers/overlay/issues).

**Before you change code** read [how it is built](docs/ARCHITECTURE.md). In short:

- It must never disturb a race: no frozen frame, no stolen focus, no crash.
- It must never show a wrong number. What is not known is shown as not known.
- It stays light. A part that is switched off costs nothing.
- It only reads the games. It never touches driving inputs or the memory of a game.
- Write all code yourself. Nothing from other overlay programs, whatever their licence is.
- No keys, no names of people, no recordings, no setups that somebody has bought. Not in the code, not in tests, not in pictures.

**To build and test:** the .NET 10 SDK is enough. `dotnet test tests/Wsr.Core.Tests` and `dotnet test tests/Wsr.Engineer.Tests` run anywhere, the app itself and `tests/Wsr.App.Tests` need Windows.

Send one change per pull request, with a test that fails without it. What you send is under the [MIT licence](LICENSE), like the rest.
