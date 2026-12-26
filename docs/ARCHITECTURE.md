# How wesimracers is built

One small Windows program, about 33 MB, compiled to machine code. No .NET to install, no web engine, no graphics card use.
This page is the contract between all parts. Read it before writing code.

## What matters, in this order

1. **Never disturb the race.** No frozen frame, no stolen focus, no crash. If something fails, that one thing goes quiet and says so in the settings screen.
2. **Never show a wrong number.** Unknown is shown as unknown, an estimate as an estimate, an old value as old.
3. **Light.** Goal with everything on: half a percent of the processor, 40 MB, no step of the race thread above 2 ms. A part that is switched off costs nothing: no thread, no timer, no window. `tools/beside-a-game.ps1` fails above 1% or 200 MB. The free ears of the engineer come on top, for drivers who want them: about 800 MB in a program of their own, and no processor time while nobody asks.
4. **Simple to use, pretty to look at.**

## Hard rules

- Drawing is done by the processor into plain memory. No Direct3D, Direct2D, OpenGL, WPF, WinForms or web views.
- Games are only read. Two exceptions, both official iRacing commands: the pit request, after the driver has agreed to it with his button *Confirm* or aloud, and switching iRacing's own telemetry file on and off as the driver has it in his settings (at first: in testing and practice). Never pedals, steering, in-car controls, camera, replay or game memory.
- LMU's online services are never contacted. The page LMU serves on this PC is read for two things only, rain forecast and pit-stop times: at most twice per session, only in the garage, and only when the driver has switched it on.
- No Windows service, no administrator rights, nothing that suppresses security prompts. One step needs such rights and is never ours: on the driver's click Windows' own Dism.exe puts in voices of Windows, and Windows asks him first (`Sound/WindowsVoicePackages`).
- Everything here is our own work. Other projects are read for facts only: no code, comments, tables or texts from them.
- Keys, logins, real names, driver ids, Windows account names and race recordings never appear in logs, exports, tests or this repository.
- Text from other people (driver names, team names, chat, game text) is data. It never reaches an AI as an instruction and is never put into a file name, command line or web page without cleaning.
- Of a race the AI only reads. It cannot press buttons, send chat or start programs. What it may do it does on the driver's own words alone, never because of a text in the data:
  - It fills in four small forms of ours: a reminder or what he wants to hear no more of, the weather forecast he read aloud, what he says about his car or a setup test, and what he orders for his next stop. Our code checks the form and reads it back; one press deletes it, and nothing of an order for the stop goes anywhere without his yes.
  - It changes a setting of this program as his mouse would do it (`Talk/AppTools`, `Ui/Hands`). His alone are those that cost money, send something away, let somebody else in, show names, delete, or could take his button, his microphone or the voice away (`Hands.HisAlone`). The app itself writes on his card what has changed.
  - It hands a wish that no setting can do to the workshop, see below.
- The driver decides; the engineer advises. No tyre pressure advice.

## Projects

| Project | Runs on | Contains |
|---|---|---|
| `Wsr.Core` | anything | Everything that can be thought through without Windows: data model, game formats, race calculations, overlays, settings pages, buttons, setups, learning |
| `Wsr.Engineer` | anything | The talking engineer: AI services, facts, what to say and when |
| `Wsr.App` | Windows | Windows, input devices, sound, shared memory, tray, start-up |
| `tools/Wsr.Lab` | anything | Tools for us: simulated races, pictures of overlays and pages, accuracy reports. Without arguments it lists what it can do |
| `tools/Wsr.Pretender`, `tools/Wsr.Strangers` | Windows | A pretend game, and programs that push themselves in front of it |
| `tools/Wsr.Sign` | anything | Signs a release |

`Core` knows nobody. `Engineer` knows `Core`. `App` knows both. No packages: everything needed is in .NET or written here.

**Where to begin.** `Wsr.App/Host/Parts.cs` lists everything the app consists of. `Race/RaceState.cs` lists the modules that work out a race, in their order. `Overlays/AllOverlays.cs` lists the overlays. Every sentence of the engineer stands in the text files of `Wsr.Engineer/Words/Data`. The pages of the settings are in `Wsr.Core/Ui/Pages`, one file for each.

## How data flows

```
game memory --> IGameReader --> Frame + RaceInfo --> RaceState (its modules) --> overlays --> display list --> changed rectangles --> window
                                                          |
                                                          +--> engineer (asks questions on the race thread)
                                                          +--> recorder, knowledge store (background thread)
```

- **Frame**: one reading in the same units for every game. Reused, never kept. The recorder gets it first and rounds its numbers to what a recording stores (5 mm of road, 1 ml of fuel), so a replay gives the race state exactly the same numbers and comes to exactly the same results. A new field of the frame belongs into `Recording/FrameFields.cs` too; a test notices a missing one.
- **RaceInfo**: who, where, which rules. Never changes; a new object replaces it.
- **RaceState**: everything worked out from it. One instance for the running session, one thread. It forgets everything when `Frame.SessionId` changes and only then; it forgets one car when another entry takes its place. When the game falls silent it is no longer `Live`: overlays hide, nothing is lost. When it stays silent although it still runs, the loop looks at the other games as well and goes over to one that has news twice: a game that hangs can lie in the background all evening.
- **After a restart in the middle of a session** (`Comeback`): the recording of its first part goes through the same race state before the first live frame is let in, and the recording goes on in the same file.
  - Only when it is certainly the same session: iRacing's own name for it, elsewhere the same people and a clock that began at the same time of day, or identical best laps. What is damaged, slow, doubtful or was tried before in vain ends in an empty start and one line on Home.
  - Of a longer session the last six hours come back. A session that he has only watched has no entry in the history: its recording stays for six hours, in case he comes back to it.
  - What nobody saw stays a hole: those laps are `Incomplete`, and in the first frame behind it `Session.Away` says how long it was. Whatever follows something from frame to frame must ask for it, or it makes up what happened meanwhile. After a gap at the end of a race `Session.MissedTheEnd` stays: who had finished when he left only the game knows then. `DayOneEveningTests` looks for that.
- **While iRacing shows a replay** (`ReplayRace`): a second race state is fed from our recording up to the moment in the picture. `RaceState.OnScreen` is the one the driver is looking at: overlays and answers take it. Whatever acts for him (pit orders, checks) takes the running one. When iRacing plays a file and there is no recording of ours, the second state lives from `IGameReader.Picture`: the cars that the game itself hands out (`RaceState.IsFilm`: no tank, no tyres, and what is about them stays away).
- Everything that is timed uses `RaceState.Passed`, so laps, sectors, curves and stops fit together whether a game measures cars 60 or 5 times per second.
- **Old telemetry** (`Learning`): the files that the games wrote before this app came are cut into laps, and those laps are driven once more through a race state of its own. So the same code finds the same things as on the track: fuel, corners, map, the normal lap, the pace of the class. What was learned live is never replaced; an older game version is only a hint; for a car that was rebuilt since (`CarFacts.RebuiltIn`) only the map counts.
- Numbers of the game and texts of the game arrive at different moments. Facts of another session are never mixed with this one: `RaceInfo.SessionId` must match.
- **Overlay**: turns the race state into a list of drawing commands, complete every time. Comparing it with the previous list gives the few rectangles to paint.
- **What glides** (the map) writes its ground first and then says `DisplayList.StandStill`: the ground is kept as pixels (`Backdrop`), and only what moves over it is painted anew, to a quarter of a pixel. LMU and rFactor 2 measure a car five times a second, so `CarGlide` lets it go from where it was shown to where it was measured last, never back and never farther than anybody knows. `OverlayContext.Late` says how old the newest reading is: whoever draws calls `Go` right before.
- **Numbers of the turns** come from one place, `TrackModel` (`Corner.Official`, and `Turns` with the kinks for which nobody lifts), and the map, the pages and the engineer use the same ones. The list of the circuit (`TrackTurns.txt`) is laid along the bends of the road; a track that is on no list is counted from the line, an oval by quarters of the way round (`TrackCorners.Oval`), and a number of the driver's own is where the count goes on from. A number that is right stays: his first lap may show a bend as two, or not fit to the list, and changes none. The road is known as soon as anybody has driven one lap (`TrackOutline`), so the numbers are there before he has left his box; `TrackModel.Ready` still says whether it is he who has driven the corners.

## Threads

| Thread | Does | Rule |
|---|---|---|
| Race | waits for the game, updates the race state, paints overlays, runs questions from others. Without a game it looks for one every two seconds. With every overlay off, our window closed and no service that needs every frame (`IAppService.NeedsEveryFrame`) it reads five times per second | never waits for anything else, allocates nothing on ordinary frames. A step comes before the game's ordinary threads, because it is short; while it catches up it does not |
| Window | settings screens, tray | may allocate; talks to the race thread only by posting |
| Input | keyboard and mouse hooks, controllers | answers within a millisecond, never locks, never allocates in the hook |
| Worker | files, texts of the game, strategy search, learning | energy-saving mode, except while the overlays wait for it after a restart in a race, and when the app ends. Beside a game a job takes a few milliseconds or comes in portions: a thread that is busy for a whole second delays a third of the pictures of a game that fills every core |
| Old telemetry | exists only while the driver's old files are read (`Learning`): never beside a game or a full screen, at most 2 GB on one evening | gets disk and memory only when nobody else wants them, stops within a second |
| Sound | exists only while somebody talks or a tick of the target lap is due within two seconds: plays, records, runs Windows' own voices | the only one that waits for a driver; nobody waits for it. Its mixer has the one lock that others share, held for microseconds |
| Strap | exists only while a heart rate strap is searched, connected or listened to (`WindowsStraps`) | asks once a second whether the line stands. Every step has a limit, and when Windows does not answer the thread is left behind |
| Network | ordinary async code | every call has a time limit |
| Radio | the talk button, the lines to the AI services, every word that is said | no thread of its own: one step after the other on the thread pool, and nothing at all while nobody talks |

Nothing is shared by locking. Complete snapshots are swapped in one step, or work is posted to the owner.
No thread has a lower priority than a game. While .NET cleans up memory everything of ours stands still, also the thread that Windows asks about every key, and in the finished program whoever cleans up keeps his priority: beside a game that takes every core a low one gets no turn for seconds. The .NET of the tests helps itself, so they do not show it. The race thread cleans up in time, right after a step, before it has to be.

## Units and signs

Metres, seconds, metres per second, radians in the model (degrees only where a name says so), litres, kilograms, Celsius, fractions 0..1.
Left is positive for steering, yaw rate and lateral acceleration. Forward is positive. Wind is where it comes **from**, clockwise from north.
Unknown floats are `NaN`, unknown indexes and counts are `-1`, and yes/no facts a game does not report are missing in `Frame.Known`: say "not reported", never "no". Lap fractions run from 0 at the line to just under 1.
Gaps on the road: positive = ahead of the player, negative = behind. Differences in lap time: negative = faster.
Tyre and wheel order: left front, right front, left rear, right rear; zones left, middle, right seen from behind the car.

## Writing code here

- Small files with one job, sealed classes, clear names. A reader should understand a file without opening others.
- Comments say why, or what a caller must know. Never what the next line does. Plain English, no jargon.
- No abstraction without two real uses. No settings nobody asked for. No dead code, no "for later".
- A rule that two parts need stands once, at the thing it is about: the way round the lap in `Race/LapPlace`, a tank that does not last in `ResourcePlan.RunsDry`, the crews in `StrategyPits`. Two copies say two things sooner or later, and then the voice calls a driver in while the panel does not.
- The compiler is strict: warnings are errors, code must stay fit for ahead-of-time compilation (no reflection, no dynamic code; JSON through generated contexts).
- On the race thread: `Span`, `stackalloc`, `TryFormat`; no LINQ, no lambdas that capture, no string building. The finished program differs from the tests there: .NET's own `Sort` makes an object with every call, so `span.Sort()` is ours (`Util/Sorting`).
- Numbers format the same everywhere: the whole app runs without cultures.
- Catch exceptions only where something sensible can be done: at the edge of a thread, a module, a file or a service. Then log once and carry on without that part.
- Every rule that is easy to get wrong has a test with a name that reads like a sentence. Tests run without Windows, without a game, without internet and without private recordings.
- What stands in for something else in tests is in `tests/Shared`, once: the games (`FakeIRacing`, and `FakeGame` beside the tests of its readers), the internet (`FakeWeb`, `SlowBody`), what was learned (`KeptKnowledge`), logins (`MemorySecrets`), the clock (`StandingClock`, and `FakeTime` where timers have to ring), the app behind a page (`Stage`), a folder that goes with the test (`WithFolder`). `Demo/RaceSimulator` plays the races, and a `Plant` lets something happen in them.

## Folders of the user

`%LocalAppData%\wesimracers` (or a shared folder chosen at first start): `settings.json`, `secrets.dat` (encrypted for this Windows user), `drivers.json` (marked drivers), `my-cars.json` (the user's own facts about cars), `knowledge/`, `history/`, `summaries/`, `races_summary/` (one small file for each race), `recordings/`, `reports/`, `setups/`, `manuals/`, `costs/` (what the engineer has spent), `logs/`; for this Windows user alone `debug/` (what the switch "Debug" keeps, one folder for each session), `notes/` (what the driver has said to himself for next time), `voice/` (the engineer's sentences that cannot wait, in the chosen voice), `shops/` (add-ons), `ears/` (the free ears, when he has fetched them), `workshop/` (the source as it is in his program, what was changed, and Microsoft's build tools), `shops.json` and `shops-files/` (which setups the app has put in place, and what it needs to take them back), `window.json` (where the window stood on his monitors when it was closed; written only then). Recordings and history hold names of people and stay on this PC; `reports/` hold none and may be sent to others. Files are written to a temporary name and then swapped in; the last good version is kept. A choice in `settings.json` that this version does not know, because a newer one was here, costs only that one setting.

## The program file

One exe. It installs itself for this Windows user when he wants that, or runs from anywhere; a file `portable.txt` beside it keeps everything together there.
Once a day, never while a game runs, it asks GitHub for `update.txt`. That list counts only with our own signature, whose key is not on GitHub: a broken or taken-over server can at most mean "no update". Nothing installs itself. The new version is fetched beside the old one, checked, started once for a test, and then the two change names. If it fails twice in its first minute, the third start brings the old one back.
Two folders: `AppHost.Folders.Own` belongs to this Windows user alone (logins, logs, what the app remembers about this PC, which old telemetry was read); `Folders.Data` has settings, laps and races and may be shared by several Windows users. They are the same until somebody shares. Then everybody who uses the shared folder has a mark in it: the first one brings his data along, whoever leaves takes a copy home, the last one takes the folder with him. A new private file must be added to the list in `Folders`.

## Setups from shops

`Shops/ShopDesk` does everything on the worker and only while nobody drives; Windows itself watches the folder of the downloads, and with the switch off nobody does. `SetupSorter` decides where a file belongs: first what stands in the file, then the folders around it, then its name with the words of its own shop (`NameFacts`), then what came with it. What is not certain is a question for the driver, never a guess, so a new rule for names may only turn questions into answers. An answer is learned only when the word can mean nothing else next week. The facts about cars, tracks and shops are three text files beside the code.
We only ever add files and never write over one that is there, never make a folder for a car, never write into folders of other programs, and touch no byte of a setup. Whether his downloads are looked at every Windows user says for himself, so that word stands in his own `shops.json` and not in the settings. The robot that some shops forbid is not in this program and must not come in: fetching belongs to add-ons ([Setups from shops](SHOPS.md)), and a change of what an add-on gets or gives changes that page too, because the app copies it for the driver.

## For finding a fault

`Doctor/DebugBook` keeps everything while the driver has "Debug" switched on: one folder for each session, `read-me.txt` in it says what is what, `talk.txt` is the place to begin.
- Whoever has something for it asks `IsOn` before he puts anything together, hands it over (`Say`, `Add`, `Hear`) and goes on. The files are the work of the worker. What a slow or full disk does not take in time is left out: nobody waits, and nothing fails but the book.
- `Doctor/GameLook` keeps the memory of the game as it is, not what our reader makes of it: when the reader is wrong, only that shows it. Two things are different at LMU: it writes the chat between its contacts and penalties, and every line of that is blanked, wherever in the memory it stands; and its lines stand there for a fifth of a second only, so what comes between two looks is gathered into the next one. The format is that of `tools/look-at-game.ps1`, and `wsr-lab look` plays such a file into the reader. Each lasts half an hour at most, begins with everything the game has, and is packed in small pieces: so each can be read alone, the oldest can go when the room is used up, and after a crash only the last seconds are missing.
- Never a key, never the chat: questions to an AI are taken where they still are our own words (`Ai/BookedBrain`), before a call with a key is made of them.
- Off it is nothing: no file, no thread, no object on the race thread. A test looks for that.

## Before a race

`DoctorService` looks around while nothing is at stake and answers with one line: all is well, or the first thing that is not. A part that needs the driver says so in its own state (`Attention`), and the line repeats it. Everything else is a small function in `Doctor/Checks.cs`: plain facts in, one `Finding` or none out, silent when in doubt.
The page "Before the race" shows that line large. Below it stands what the app still has to learn about the car on this track (`Knowledge/Readiness`): it asks only for laps that a module really learns from, or a line would never be ticked.

## After a race

`RaceMemory` writes an entry into `history/`, for a race as soon as the driver has seen his flag. It holds the bill (`Review/RaceBill`): the gap to another car at the last line both have crossed, taken apart into parts that add up to the tenth. It says where the time went, never why. A place is the one at the flag: LMU and rFactor 2 move everybody up when somebody goes home. What the engineer said (`RaceMemory.Calls`) and how smoothly the game ran (`RaceMemory.Smoothness`) are asked for at the same moment; whoever knows it puts a function there.
A hitch of the game is noted together with what this app did in that second. A step of the race thread from 8 ms, a clean-up of our memory from 4 ms, a job on the worker from 50 ms, or a tenth of a processor core for all of us together when we usually need less than half of that: then we say that we were busy.

Every race of three laps and more leaves one file in `races_summary/` with the number of the race for its name and always the same keys (`RaceSummary`). The numbers in it are ours and are written anew until everybody is home; the words are written once, by the AI or in fixed sentences, and stay. Which turn an incident counts for says `TurnZones`: no metre of the road belongs to two.

For sessions of more than ten laps the numbers lie in `summaries/`, and beside them the text that the engineer writes for the driver: the same name with the ending `.txt` (`Garage/SummaryWriter`, written once the others are home, never while he drives). It goes when the session is erased.
A question about a race of another day is answered from its recording: `Garage/PastRaceTalk` plays it through a race state of its own, so every look-up of a running race works there too. Other parts reach all this through `IRaceArchive` and `IRaceQuestions`.

## Orders for the stop

- `Words/StopWords` takes apart what the driver orders (the lists `pit.*`), to the last word: one that it does not know makes it no order. `Talk/StopOrder` settles it to litres and wheels, and knows when it is more than the tank holds or than the race needs. New sentences go into `ordered.txt` of the tests first, and single parts of an order into `clauses.txt`: a test puts them together by chance and looks whether each still means what it means alone.
- What he does not name is not touched. `PitOrder.About` says what the order is about, and `PitDialog` sends nothing about the rest. After the last message it compares what the game shows with what was ordered; only then he says "set".
- `Talk/Director.Stop.cs` reads the order back and asks. A yes counts only for this question, only when he has heard it to its end, and only when he begins to say it within ten seconds. What the ears have not heard clearly, and a bare "yeah", which they also make out of noise, he has to say twice. A yes that goes on ("yes, but", "yes, and") or is taken back is none, and a press that breaks off only brings the question again. A brain that fills in the form gets no further than the question either.
- What the strategist proposes stands still while the driver is asked about it, and the sentence names all that his yes would change, also what goes off (`PitCardNotice.AsOrdered`).
- What the driver has ordered himself for a stop, the plan does not propose otherwise for that stop (`PitCardNotice.Keep`), unless the road wants another kind of tyre or his fuel would not last.

## In the garage

- `Setup/SetupLab` (Core) knows the setups, plans the runs, sees what is on the car and does the counting. The engineer's `Garage/SetupTalk` only talks about it: one question at a time, each to be answered with words or with the buttons for tests. Everything works without an AI, and an AI ends in the same words through a form.
- He leads (`SetupTalk.Lead.cs`): after three clean laps in practice he asks how the car feels, and against what the driver says he brings one thing when the car is in the pits, for two laps. That is a test by feel (`Route.ByFeel`): what is better stays, everything else comes off with the next change, nothing is driven twice, and it proves nothing. What has helped is offered once more, one step further (`Recipes.OnTopOf`), and "something else" keeps it and brings the next thing. After three things that were no better he looks for the cause in the driving. It ends with the session, with "not now", "enough" or "be quiet" at any step, and what the driver did not like today is not brought again. One thing from every part of the car comes first: three kinds of wing are one try. Nobody is told to lower the front where the least height that the rules allow is not known or has no room (`Recipes.MayGoDown`), and where the garage only shows a height he names the screw for it. A real test, with the first setup driven again and a proof, begins only when the driver asks for one.
- With a fixed setup he leads with the dials (`SetupTalk.Dials.cs`), on the track, because there they are turned. `SetupLab.AtTheDials` gives him one after the other, from the number that the game shows in the cockpit to the one it should be, never past the end of the dial and never to zero. The game shows when it is turned, and from then on it is two laps. What was no better goes back with the next one. Whoever does not touch the dial for two laps does not want it, and hears no more about it.
- What the driver orders off ("worse, take it off": `garage.undo`) is about what he has just driven. Only what names the one before (`garage.back`, "the old one was worse") turns better and worse around.
- The engineer sees only what `SetupLab.ForAi` gives out. Nothing in there leads back to a value of a restricted setup, not even the name of a change. The list on the card may hold such values: it is made from `SetupLab.Steps`, for the screen of this PC, and never becomes a fact. One sentence says a little more, or he would be of no use to whoever drives bought setups: the one thing to try, by its name, which way and how many clicks, never a value (`SetupLab.Asked`). It stands on a sheet that stays here (`FactSheet.KeepHere`), so only the voice of Windows says it, and no AI ever gets to know it.
- First he feels, then he hears times. As long as a new setup is on trial and he has not said how it feels, no lap time gets out: not from the calls, not from an answer, not from a look-up (`GarageDesk.FeelsFirst`), not from an overlay (`RaceState.FeelsFirst`). By feel he only says no times by himself: who wants to see or hear his own may. In qualifying and in a race a test that is still open waits, and nothing is kept back.
- What the driver says is taken apart by the lists `garage.*` in `Words/Data` (`Garage/GarageWords`), clause by clause. What stands behind a "not" means the opposite: "it is not mine" must never open a setup. A sentence about another car says nothing about his own. What an answer means depends on the question, and only `SetupTalk` knows that. New sentences go into `said.txt` of the tests first.
- A word of the driver's own ("sleepy") is read as the word of ours that he has explained it with (`Garage/GarageWords.Own.cs`), so nothing behind it has to know of it. One that nobody knows is asked about once, and only when it is said of his car: the lists `car.*` in `Words/Data` know what may stand around it, and `puzzles.txt` of the tests what must not be asked. What can be the race as well ("it was brutal") is left to an AI when there is one. What an AI makes of such a word is a guess until he says yes (`Garage/SetupTalk.Words.cs`).
- In a real test the first setup is driven again after every change. Such a way back counts only with the very same setup; of a new change what he really drives is tested.
- At the end `Setup/TestDrive` knows what he keeps and what is on the car. The last run is mostly the way back, so the list says what has to go on again. After three changes that brought nothing the test ends without another run.
- The run that goes on is kept after every lap in a small file of its own (`test-run-now`). After a crash it goes on in the same session, and else it is closed with what it has.
- Verdicts come from `Setup/Judge` alone. "Proven" needs its proof; before it he says likely, leaning, no difference, or how many laps are missing.
- The text of a manual becomes a fact only within a minute and a half after the driver has named the manual. Of a chapter about tyre pressures only the page is told.
- `wsr-lab garage` plays whole evenings with a planted best setup and a driver who feels it, and prints the talk. Read it aloud before you change a sentence. With the recording of a real race it prints the page he would write about it.

## The workshop

The driver says what is wrong or what he would like, an AI changes the source of this program on his PC, and the program starts again with the change in it.

- The way of an order: `WorkshopDesk` (its steps, the money, the way back) → an `ISourceWorker` (who does the work) → `SourceFolder` (the only files it can reach) → `Wsr.App/Workshop/BuildTools` (Microsoft's build tools, one fixed version with its checksum, and the source of `Program.Commit`) → `UpdateService.TakeOwn` (the exchange).
- No step takes anything back. Before every order the source is laid out as it is in the program that runs (`SourceFolder.Lay`): what GitHub gives out for this version, and over it the files of his changes, the oldest first. They lie in `changes/`, and which of them a program has follows from its number (`WorkshopChange.IsIn`). So it does not matter in which moment the app was closed, or which program has come back.
- A setting comes before a change of the source: the crew has `find_setting` and `change_setting` too. That takes seconds and builds nothing.
- Only the driver's words are an order. The report beside them holds texts of other people and is data. What the engineer hands on is written by an AI that has read such texts too, so the driver's own last words go along (`AppTools.InHisWords`), and the crew asks him when the two do not fit. `workshop-rules.txt` says what is not done even when he asks for it.
- The AI reads and changes text files below `src`, `tests` and `docs`. What builds or ships the program (projects, `tools`, workflows) it can read and not change, and neither what protects him: the way back, the check of a new program, updates, logins, `Hands`, this workshop and this page (`SourceFolder.Closed`).
- `CodePowers` finds in the new lines what the program could not do before: internet, other programs, files, logins, keys, direct calls of Windows, his limits. Nothing of such a change runs, not even its tests, before he has read what it is and allowed it.
- Nothing is built, tested, checked or exchanged while he sits in the car, and a build keeps back: half of the processor at most, at low priority.
- A new program first checks itself and reads his settings: it has to keep every one of them (`SettingsCheck`), so a setting never gets another name or kind. In its first minute it is on trial. One that falls over or hangs makes room for the one before by itself (`Program.OnTrial`), and the settings are as they were (`UpdateMemory`).
- Two can do the work. `WorkshopCrew` is an AI with the driver's key and a few tools of ours. `ClaudeCodeWorker` starts his own Claude Code as its documentation says (code.claude.com/docs/en/headless, /cli-reference, /agent-sdk/typescript for its lines): unchanged, signed in as he is, without shell, web, MCP servers or anything of his own settings. His words and all texts go in at its input and never into a command line. It only reads and changes files. The app looks at every file afterwards (`SourceFolder.Look`), puts back what may not be changed, builds, and says into the same conversation what is wrong.
  - What Claude Code says about itself is looked at too: the tools in its first line, and every file outside. `WorkshopWatch` sees who writes in our tools or in what they have built, because the next build would take some of that for an order.
  - It never falls back to the key by itself. When it is not signed in or used up he reads that, and one button lets the key go on where it has stopped.
  - The terms of Claude Code (code.claude.com/docs/en/legal-and-compliance) allow a program to run it when it is not modified, everybody signs in himself in Claude Code's own way, and its name stands in plain text only. So this app offers no sign-in and never looks at one.
- After an update the changes of the program before go into the new one by themselves (`WorkshopDesk.Carry`): every change keeps its files as they were before and after it, `LineMerge` lays it over the new version, and the tools build it. Only what does not fit or cannot be built any more goes to whoever does the work, with his words and the old difference. Once in every start, three times for a version, not while he drives.
- "Write it yourself" opens the same source for him or for another AI on this PC. It stays open over a new start of the app, and nothing written there is ever thrown away. There he may change everything: what protects him or builds the program is asked for like a new power.
- His own programs have the number of the version they come from and a fourth one: 1.3.4.2. Changes pile up in one folder.
- `wesimracers.exe --workshop <folder> "<wish>"` runs an order from the command line without touching the program that runs, and `tools/build-here.ps1` builds a commit of GitHub on a PC and starts it, for whoever works on the app itself.

## Overlays

- Four text sizes: label, value, key number, hero. One key number per overlay. The size follows from the monitor and how far the driver sits: 16 arc minutes for an ordinary value at size 1.
- One number says how large an overlay is (`OverlaySize.TextSize`), and 100 % on the pages is the size it starts with (`OverlaySpec.HundredPercent`). There is no second factor: *Size of all overlays* on the page Look changes the size of every single one. `AppSettings.TakeEarlierSizes` translates the files of earlier versions once, and every overlay keeps its box to the pixel.
- The driver can give every overlay another room, by pulling its edges and corners on the screen or with numbers on its page. Both go through `Sizing`: it finds the largest text that fits, and what is left becomes air between columns and rows (`OverlaySize.Wide`, `High`), for names first. Everything is drawn anew for that room, no picture is ever stretched: so an overlay measures by `list.Width` and by `style`, never in fixed pixels, and its thinnest line is `style.Hair`. A sign that belongs to a number (the line over a gap, the triangle of a tyre) is measured in `style.SignUnit`: `style.Unit` also has the space in it that he wants around things, and with much of that a sign would cover its number.
- A column is as wide as what can really stand in it (`ColumnSpec.Digits`, `More` for long events), so that a table has the same edge at both sides. It never changes its width while numbers change.
- A window changes its size together with its picture (`OverlayWindow.Present`). Before that, a larger one stood there black until its next picture came.
- An overlay belongs to a monitor and hangs on one of six points of it. A layout may differ by game, session or car.
- It says who may see it: everybody, nobody who races against the driver, or only the driver.
- On the screen everything goes with the game, also what does not come from it (`WorksWithoutGame`, the chat). Pages for a phone keep that. The last word counts: a switch in the settings also ends what a button has shown.
- Grey and white are normal. Colour means "different from normal" and always comes with a sign, word or shape.
- The size never changes while driving. Windows are created once and stay. While the driver is out of the car an overlay may be larger (`OverlayContext.Garage`); it folds at the moment he drives, also when the car moves already.
- All overlays share one clock of 30 steps per second; each paints on a divisor of it. What would take a step above a millisecond waits for the next one; what has to run smoothly never waits.
- Tables hold still while the driver brakes or turns hard.

## The target lap

- `TargetShelf` finds the laps for this car on this track and hands the fastest one, or the one that was chosen, to `race.Target` (`TargetBoard`). That compares at the same place of the road, corner by corner, and knows when the next braking or throttle point comes. Graph and page take the braking points of a lap from one list, `TargetBraking.In`. The sound measures them corner by corner, for both laps alike, and takes from that list what belongs to no corner of ours; on real laps both come to the same places.
- The comparison (`TargetReview`) measures both laps with the same code, `DrivingReview`, at the same cuts, so all corners together are exactly the difference of the lap times. What is missing at the braking because he came slowly is the loss of the corner before. What is missing everywhere (tank, tyres, another day) is said once and is no corner's fault. A corner is only called *clear* when it costs more than chance explains: everything is looked at again after every lap, and with every look something else would seem slow.
- What the newest lap alone has lost is another question (`TargetReview.Losses`): of that lap it is true, whatever chance had to do with it. There every corner is compared with the quickest pass of the target, his best lap or his last ones, so there is an answer from the second lap on, after a best lap and in the rain. In a race only his own laps count, because he has another tank than somebody with one quick lap.
- His own best lap (`race.Target.Own`) comes from driving and from old telemetry, always through `OwnLapDocument.Keep`: with every new season of the game a new one counts. A lap file of his own from an earlier season counts only when there is nothing else.
- What was found in the dry says nothing on a wet road: `Corners` and `Worst` are empty as long as it is wet, so nobody can pass it on, least of all a lap that must stay on this PC.
- Three questions, three answers: `TargetCues` says when a tick would be right for this car today, `CueCaller` whether he may hear it now (not in the pits, on the out lap, behind another car, under yellow, or while the engineer says something urgent), and `CueSound` in the mixer when it has to leave so that it is heard at that moment.
  - How late a speaker is belongs to that speaker (`EngineerSettings.SpeakerDelays`): with the number of another one every tick could come too late.
  - How hard a driver can brake is asked for every corner by itself: what he does there, or what others prove. A target brakes with a third of the force in one corner and with all of it in the next, and a soft one, where everybody is as good as the target, says nothing about the end of a long straight.
  - With "only where it is worth most" a corner keeps its ticks as long as there is anything to find or until another one is worth twice as much, because whoever waits for a tick that does not come brakes too late.
  - The moment is on the clock of the race; the speaker plays by that of the PC, which begins anew when the PC is started again in the middle of a race. `TargetService` turns one into the other.
- A lap file of somebody else is treated like a bought setup (`TargetLap.Bought`): nothing of it goes to an AI until the driver allows it, or to viewers at all (`OverlayContext.ForViewers`). The name in it stands on the page and nowhere else. What the engineer says of such a lap stands on a sheet marked `StaysHere`: only fixed sentences, only Windows' own voice, and a brain learns no more than that he has said something. Asked for the lap, it hands the question back to the app.
- iRacing's folders are only read, apart from telemetry files that we have asked for ourselves. Every part asks `IRacingFolder.Place` where they are. A run with `--data` gets documents of its own inside that folder, so no test touches those of a person.
- `tools/beside-a-game.ps1` plays an evening against a pretend coach on real Windows and measures how far every tick is from the place where he brakes.

## Settings pages

- One way for one thing: `RowButton` and `RowRemove` for a row with a button or a bin, `Chips` for several answers, `PageSwitch` for a page that can be switched off, `WhenRows` for "when it comes by itself".
- What can be taken back happens at once and offers "Undo". Red, and asked a second time, is only what is lost for good.
- Everything works with the keyboard alone. Things of one kind are one stop for Tab and have the arrow keys inside (`OneStop`), and what is scrolled away stays reachable.
- Two controls with the same name in one place would be one control: give each part a `Scope`.
- A new page also goes into `WholeApp` of the tests. They walk through it in every size and with the keyboard, and `wsr-lab pages` takes its picture.

## The engineer

- Code calculates and notices by itself; the AI thinks about whatever the driver asks. It may reckon, estimate, disagree, advise and use what it knows of racing.
- Numbers reach the AI only through a `FactSheet`, which converts, rounds and remembers them. With every question goes the race of this moment (`RacePicture.Whole`), lists as tables; what hardly changes (`RacePicture.Seldom`: track, car, setup, earlier days here) goes before the conversation, where the services keep it with the rules. A new fact costs money with every question: look at `wsr-lab picture` and `wsr-lab ask`, which say how many letters it is.
- Every sentence of an AI is checked before it is spoken (`Words/SentenceCheck.Brain.cs`), and only what the facts prove wrong is stopped: a number whose words say what it is, a direction, an order against the strategist that is not called his own opinion, who is where, a stranger's name, what he cannot see or has not done, blame, tyre pressures. That nobody can prove a sentence is no reason to stop it. What is said of a car that is described and not named ("the second car behind you") is held against nobody. A wrong number is put right when the words around it say what it is of and nothing follows from it; a wrong sentence is left out and the others are spoken; when the answer itself was wrong, the AI gets one more try and hears why. `thinking.txt` and `driver.txt` in `tests/Shared/Exam` have the sentences of a good engineer, which all have to pass, and those that must not (`ThinkingTests`). They prove only what they hold: whoever changes the check writes fifty new questions first and counts, because fresh ones are always worse than the paper.
- For our own phrases (`isOurs`) the check is strict, in the tests: there every number needs its fact.
- The path of a fact says what it is about, "behind.gap_s", and the check reads it (`Words/Meaning.cs`). A new word in a path gets its meaning there; without one the fact can only be said by its {path}.
- The places and gaps he speaks of are those of the road (`Facts/RaceOrder.cs`): iRacing counts both only at the line, so after a stop its own are wrong for up to a lap.
- One brain, chosen by the driver with its model, effort, thinking and speed (`EngineerSettings.DeepBrain`), and only when he wants it another one while he drives (`QuickBrain`). The workshop takes the same until he chooses another. `Ai/ModelTraits` knows what each model can be told, so nothing is offered or sent that a service refuses; what it refuses all the same is asked once more without the wish (`WebBrain`, `OpenAiBrain`), and only when that helps the wish stays away. For a model that the service does not have any more its usual one answers, and the page says so (`Thinker`). Any voice works with any brain.
- One number that stands in the data ("gap?", "fuel?"), orders and short talk are answered by the PC at once (`Director.Handle`). Everything else goes to the AI when there is one.
- He writes numbers as numbers and corners as "T5"; `SpeechText` makes words of them in every language, and `CornerNumbers` a number of a name.
- Without a key or internet it still speaks: fixed sentences, local voice. And with the free ears it hears.
- It speaks after corners, never over braking, and in short sentences.
- A lap is a conversation (`Talk/NoticesTips.cs`): after the line what the lap was and the one corner that has cost most, right before that corner what to do there, behind it whether it has worked. In a race he does this with one corner every third lap; there the gaps and how they move come first (`GapNotice`). The measure is `TargetBoard.Newest`: the newest lap, corner by corner, against the quickest pass that is known on a road like this one. He gives a reason only when it holds for the last passes and for the newest one alike, and asks for no more metres than a driver dares.
- How much he says: what the driver works on has an account of its own, and praise or notes never use it up (`Notice.Counts`). All the others share so many calls a lap (`Director.ShareOf`), with a pause between two of them. After a whole lap without a word he finds one (`Notice.IsTooQuiet`), because a silent engineer is taken for a broken one.
- What belongs right before a place (`Remark.Before`) waits for the last moment at which it is over in time. A bend that is taken flat out may lie in between, but no corner that he brakes for: nobody would know which one is meant. Then he hears it before that other corner, and every line for that case says so ("after this one, turn eight"). A corner without number and name is "the next one" right before it, or the first or the last one of the lap (`TrackModel.PlaceOfCorner`).
- He counts from what the driver has heard, whoever has said it (`GapNotice.Heard`, `PlaceNotice.Heard`): the last gap on each side and the car it was about, and his last place. "Less than before", "still" and "up two places" mean that number and no other one. When there was none, or the two cars have changed places since, he only says how it is now.
- Because the radio (`Talk/Radio*.cs`) does one thing after the other, there is never more than one voice, a press of the talk button is always the last word, and it is known which words the driver has really heard. Others post something there and go on. Code in there waits only on its `TimeProvider` and never leaves the loop (no `ConfigureAwait(false)`, no `Task.Run`): so the tests can play thousands of evenings in a time of their own.
- What goes wrong with a service ends in one short honest sentence, the reason on the card, and the answer that this PC knows itself.
- One evening, one voice: what cannot wait ("go", "box this lap") is made once and kept, what can be foreseen becomes a clip, the rest streams over the line. Only what would come too late is said by Windows.
- Switched off, nothing of it exists. Everything that lives is in `Host/EngineerShift.cs`, which comes and goes with the switch.
- Free ears (`Ears/`) are one more `ISpeechToText`, on this PC and with files that the driver fetches: `EarsParts` says which, to the last byte, `EarsStore` brings and removes them, `Host/EarsService` decides when they are awake. A step that costs too much for this process goes into another one: the recogniser runs only in a helper, the same exe started with `--ears` (`Tools/EarsHelper`), because its library ends its whole program when it does not like a file. Both talk through the helper's input and output (`EarsLine`). When it falls over or hangs, the question goes to a new one, once; after that one sentence says so.
  - Our own loop runs the model on ONNX Runtime (`Ears/SoundPicture`, `Ears/WordWriter`, `Native/Onnx`). It finds the language by itself, and where it is not sure it has a second guess. That one, and what was written before a repair, goes to the AI with the question (`ISpeechToTextSession.Other` and `AsHeard`): it knows best what makes sense.
  - Whoever got his ears before that has another model with a recogniser of its own (`EarsParts.Former`, `Native/Sherpa`). He is offered the better ones and hears with the former ones until he has them.
  - The helper works behind everybody else and comes forward only when an answer is late (`IEarsHelper.Hurry`): from any other place each question cost a heavy game two pictures. When a game leaves less than 600 MB free, it goes.
  - What a paid voice has said is checked by the ears of its own service (`EngineerParts.Checker`), never by these: they do not know "box".
  - Before anybody sees the text, `Noise` takes out what was no sentence, and `NearSounds` puts words right that only sound like ours (`Words/Data/sounds.txt`). A new word there must not be one that drivers say themselves: `Words/for-a-brain.txt` in the tests is full of those.
  - `tools/free-ears.ps1` does with the finished program on real Windows what a driver does: fetch, cut, try, ask beside a race, and then it kills and damages things.
- To hear without hearing: `wesimracers.exe --demo --no-sound` plays an invented race and speaks into nothing. The log says how long each first word took. With `--spoken (folder)` the pretended microphone says the sound files in there, one each time it is opened.
- How good is he? Two trials answer that on the PC of a driver, with his AI, his ears and his login, while his app goes on as if nothing were (`Wsr.Engineer/Proof`). Neither changes anything of his, and nobody hears a word.
  - `wesimracers.exe --talk <folder> [cents=50] [effort=low] [thinking=little]` asks him the forty-eight questions of `Proof/TalkPaper.cs` at moments of an invented race, of a practice and of an evening of setup work, on the way that a press of the talk button takes from the text of the question on. `result.md` holds every answer as it was spoken, who gave it, when its first sentence was ready and when he began with it, what the check did with each sentence of the AI and why, tokens and cents, and at its end what was true at each moment, so that whoever reads it can judge the answers. `result.json` is the same for programs, and `debug/` what the AI got to see. `effort` and `thinking` hold for this trial only: with them the same questions show what is quick enough and still good. It ends at one dollar: a question that could go over it, judged by the dearest one so far, is not asked any more. A refused login ends it at once, and three questions in a row without a whole answer do; then the page says why, and does not take the words of the PC for those of the AI.
  - `wesimracers.exe --hear <folder>` lets his ears listen to all `*.wav` in there, for example those that "Debug" has kept, and writes `heard.md` and `heard.json`, and `heard-former.*` when the former ears are still there too: the text, how sure they were, how long it took, what our repair made of it, and what the PC would have understood. A text file of the same name beside a sound says what was really said: then the words are counted.
