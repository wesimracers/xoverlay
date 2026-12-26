# wesimracers

**One light overlay app for iRacing and Le Mans Ultimate**, with rFactor 2 too: overlays, wheel buttons, stream tools and an AI race engineer who talks with you. Free and open source, made in C#. No account, no adverts.

![The overlays during a race](docs/pictures/race.png)

## Why this one

- **Light and smooth.** Everything on costs about 0.6 % of the processor and 30 to 40 MB of memory, and nothing of the graphics card. It is one small program and no web page in the background: the graphics card and nearly all of the processor stay with your game, so nothing of it makes your game stutter.
- **One app for all your sims.** iRacing, Le Mans Ultimate and rFactor 2, each with its own places on your screen. No second overlay program.
- **Several people, one PC.** Every Windows user has his own settings, or you share settings, laps and keys.
- **Any wheel does what an expensive one does.** Every button can press keys, start programs or control the app, with a second layer of functions while you hold one, and profiles by game and car.
- **Nothing gets in your way.** While you race no window, no dialog and no notification opens on any of your monitors, and Windows' own *Do not disturb* goes on with the game. Only Windows' own security questions, and programs that run as administrator, still come.
- **Twitch and YouTube built in.** Chat in the car, your engineer reads it to you when you like, and one press starts the whole stream with OBS.
- **The last 30 seconds.** Something happens, you press a button, and the film is on your disk.
- **Your scripts at the right moment.** On a button, when a game starts or ends, once a day or once a week. Let an AI write one for you, and the app runs it after your yes.
- **Everything in your Google Drive.** The settings of iRacing, Le Mans Ultimate, your wheel, your tools and this app, once a day. Or without Google: two files that you copy by hand.
- **An AI race engineer.** Where you lose time and in which corner, where to brake later or earlier than your better lap, in which sectors you are weak or strong, what your rivals do on their tyres, and when to stop. With a key for ChatGPT, Claude, Gemini or Grok, or your ChatGPT sign-in. The usual questions he answers without any AI.

## What it does

**Overlays that stay calm.** Relative, standings, fuel, tyres, sectors, weather, strategy, map and eleven more. Grey is normal, colour means something. Relative counts its seconds the way iRacing's own does, in every game, and when a faster class really reaches you is told apart from that. The lap count says how many laps you will really have done at the finish. Every game keeps its own places on your screen.

**One panel for right now.** It shows the single thing that matters in this minute: a faster class coming, your box, a slippery corner, a duel, the stop window.

**A race engineer.** After every lap in practice he tells you which corner cost you most, reminds you right before it, and says whether it worked; in a race he tells you the gaps and how they move. He speaks after corners, never over braking. He knows fuel, tyres, rivals, traffic, weather and strategy, and tells you when he does not know. That works without any AI and without internet. You can also hold a button and talk with him for free: with his free ears, an optional download, he understands the usual questions on your PC. With your own key for ChatGPT, Claude, Gemini or Grok he thinks along, and you can ask him anything: he has a handbook about setups and driving and a sheet of the car you are in, and he remembers what you tell him to. What the data prove wrong he does not say. English, Portuguese and Spanish.

**Drive against a better lap.** Lap files of a coaching service are found by themselves, and without one it is your own best lap. Its next braking point runs towards you in the overlay, three ticks lead to it if you like, and a page says which corners cost you time, and why.

**A setup engineer.** Say what bothers you and how much time you have. You get a plan of test runs, the feeling counts first and then the times, and nothing is called better that is not proven. Setups that you download from a shop find their folder by themselves, for the right car and track.

**Buttons.** Every button of a wheel, a button box, the keyboard or the mouse can press keys, start programs or control the app. Profiles switch by game and car.

**Nothing interrupts you.** Windows of other programs go away while you race and come back afterwards.

**It changes itself.** Say what is wrong or what you would like. A setting changes at once; for anything else an AI, with your key, changes the program on your PC, builds it and starts it again. One click takes it back.

**Your pulse.** Straight from a heart rate strap or watch, over the Bluetooth of your PC. No other app, no account, no phone.

**The last 30 seconds.** Something happens, you press a button or say "save the clip", and the film is on your disk. The graphics card makes it, and no other program is needed.

**A new PC in one evening.** Once a day, when the PC shuts down, the settings of your games, your wheel, your tools and this app go into a backup: a folder, or your own Google Drive. On a new PC it brings them back. Your own scripts have their place too, on a button or when a game starts.

**For viewers and the family.** Overlays for OBS, a garage cover, a pit wall on your phone, race chat, and a sign for your door that says when you are free.

## What it costs your PC

| With all overlays on | |
|---|---|
| Processor | about 0.6 % of the whole PC |
| Memory | 30 to 40 MB, about 50 while its own window is open |
| Graphics card | nothing: everything is drawn by the processor, and only what has changed |
| Program | one file, 35 MB |
| Clip of the last 30 seconds, only if you switch it on | about 200 MB more on a screen of 3440 x 1440, 0.1 % of the processor, and the part of the graphics card that makes films |
| Free ears of the engineer, only if you get them | 500 MB on the drive and about 650 MB of memory while you drive |

Measured on a Windows PC with four cores, beside pretend games with 60 to 128 cars. *Home* shows what it costs on yours.

## Start

1. Download [wesimracers.exe](https://github.com/wesimracers/overlay/raw/main/dist/wesimracers.exe) and open it. Older versions are in [versions](versions).
2. Windows may say *Windows protected your PC*, because the program is new. Click *More info*, then *Run anyway*. Only a PC with *Smart App Control* switched on gives you no such choice: it runs signed programs only, and this one is not signed yet.
3. Answer a few short questions, or skip them. Overlay Manager and InputForge are imported if you used them.
4. No race at hand? Open a saved replay in iRacing: the overlays with *Show in the garage* follow it.

iRacing needs nothing. In Le Mans Ultimate switch on *Settings, Gameplay, Enable Plugins*. rFactor 2 needs its well-known shared memory plugin. Drive in a window without a border.

Everything else is in the [guide](docs/GUIDE.md).

## What it never does

It only reads the games. It never touches pedals, steering or the memory of a game, never answers for you, never hides security questions of Windows, and needs no administrator rights. On its own it sends a game only two things, both official commands of iRacing: your pit-stop order, after you have said yes to it or pressed confirm, and iRacing's own telemetry recording on and off, in testing and practice, until you choose something else. Keys go to a game only from buttons that you gave this job. In your setup folders it only ever adds what you downloaded: nothing there is replaced or removed, and *Undo* takes it out again.

**iRacing and AI:** iRacing's terms name AI tools among the forbidden ones and do not say what is meant. This engineer reads, calculates and talks, as spotter programs have done for years. Nobody has an official answer, so the choice is yours. Everything else in the app works without him.

## Your data

Everything stays on your PC, unless you set up a backup in a cloud of yours. Two files hold all that you have chosen, `settings.json` and `credentials.json`, and the second one is locked. With the free ears your voice stays here too. Only with a key or a sign-in an AI service gets the numbers of the race and what you say, and driver names only if you leave that switched on. We have no server and no statistics. [Privacy](docs/PRIVACY.md)

## Build it yourself

With the .NET 10 SDK: `dotnet publish src/Wsr.App -c Release` on Windows, `dotnet test tests/Wsr.Core.Tests` anywhere. [How it is built](docs/ARCHITECTURE.md)

## The old app

Overlay Manager 1.2 is still there, with its source: [versions/overlay-manager-1.2](versions/overlay-manager-1.2).

## Licence

[MIT](LICENSE): use it, change it, do whatever you want with it. What others have made and we use, stands in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). How to help stands in [CONTRIBUTING.md](CONTRIBUTING.md), and what to do about a security problem in [SECURITY.md](SECURITY.md).

Not connected with iRacing, Studio 397, Motorsport Games, Image Space, Twitch, Google or any AI company. Their names belong to them.
