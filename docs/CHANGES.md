# What is new

The app shows these lines to everybody before an update. One line for each thing, in words a driver understands.

## 0.2.9
- *Sectors* has a new line *Est.* above *Best*: the time that this lap becomes if you drive the rest like your best one.

## 0.2.8
- *Sectors* shows the newest three: the running one live, and the two before it. They keep their time and their difference until newer ones push them out, also over the line and after a new best lap. *Sectors shown* in its settings changes how many.
- Repaired: in OBS *Sectors* left an empty strip at its side on tracks with more than three sectors. Now it is equally large on every track.

## 0.2.7
- *Damage* shows wheels: red when a tyre is flat or the wheel is gone, and yellow or red when a front wheel is bent. The app feels that because you have to hold the steering wheel to one side on a straight after a hit. It takes some straights until it is sure.
- Repaired: *Relative* stood still while you braked or turned, and then jumped. Now it runs all the time.
- Chat finds a sign-in that your other Windows account shares, without a new start.

## 0.2.6
- *My sectors* is now called *Sectors*, and the old *Sectors* is now called *Compare*. Your places and settings stay.
- Repaired: *Sectors* and *Delta* stood still while you braked or turned, and then jumped. Now they run all the time, and every time in *Sectors* has three decimals.
- Repaired: *Damage* missed hits in Le Mans Ultimate. Now it takes the place of the hit and the dent from the game itself. A touch without a dent shows nothing.
- Repaired: *Side bars* showed cars in the online qualifying of Le Mans Ultimate, where nobody else is on your track.

## 0.2.5
- New overlay *Damage*: your car from above and nothing else. A side that was hit gets yellow for a light hit and red for a hard one, until it is repaired.
- New overlay *My sectors*: the running sector on top, below it the ones before with their time and difference, then your last lap, best lap and optimum. It grows downwards on tracks with many sectors.
- Alerts: a sound when a car stands on the road less than 5 seconds ahead, with its own volume.
- Map: the cars are bright yellow, or in the colours of their classes if you want that. Every class has its own shape: circle, square, triangle, diamond. Only you and the cars one place before and behind you carry a number, and in a fight the numbers step aside so that all three can be read.
- Engineer: of a lapped car he tells you one to three seconds before you are there, and never afterwards. The gap to the car ahead or behind is told only when the two of you will be together within about five laps.
- The page *Overlays* leads to those for your viewers in OBS, and *Stream and phone* to connecting OBS.

## 0.2.4
- Map: when a game has one name for several layouts of a circuit, all of them are kept. The right one comes by its length, and while you drive the app sees whether the road fits: a wrong map goes after the first corners, and the right one comes, or is learned on that lap.
- Repaired: old telemetry of an evening on which no lap was valid stopped the learning. Now it teaches the map.

## 0.2.3
- New: your own overlays stay off the stream. Stream and phone, "Keep my own overlays off the stream": you see them, OBS does not.
- New: "Put them into OBS" makes a box in your scene for every overlay that viewers shall see. Move and pull each one there like your camera; what you have placed stays where it is.

## 0.2.2
- New: two Windows accounts, one sign-in. General, "Other Windows users of this PC", "Share your sign-ins too": ChatGPT, Twitch, YouTube, Pulsoid and the backup in Google Drive. Switch it on in both accounts, and what you sign in to in one works in the other.
- Repaired: after you have typed in the code for the shared keys, the app offers to start again. Without that, Chat went on saying that the keys are missing.

## 0.2.1
- New: you choose the folder for everything that the app writes: settings.json, credentials.json, races, laps, scripts, logs and the rest. General, "Where your files are" shows what lies where and opens each folder. Copy that one folder and you have a backup by hand.
- New: the clip films the part of the screen that you choose: all of it, the middle third of three monitors, or a part of your own. Stream and phone, "Part of the screen".
- New: viewers of your stream can get that part too. The app cuts the game in OBS to it when the stream starts, and "All of it" puts it back as it stood.
- Standings and Relative: BEST takes every lap that somebody has driven, the invalid ones too. "Laps for BEST" brings back what the game counts.
- Inputs: the gear stands above the speed, and the lines get the room.
- Standings and Relative: Fuel, Info and Weather stand side by side above or below the rows, each with a size of letters of its own. Fuel has one size of letters.
- Scripts: a pause beside the bin. A paused script keeps its place and does not start by itself.
- Your engineer and a fixed setup: he speaks of the brake bias and of nothing else, no TC and no ABS.
- Backup: what you have typed in for your own Google project goes along with your keys, locked with your code.
- Fixed: the workshop asks you after the amount that you have set for a whole order, not for every one of its runs, and shows what all runs have cost.
- Fixed: new code that names the file tools of Windows by another name is told like any other.
- Fixed: a question about a past race could keep your engineer waiting for ever.
- Fixed: with Debug on, lines of the log that waited for the next session could land in the folder of the session before.

## 0.2.0
- New: a backup of your games, your wheel, your tools and this app, once a day when the PC shuts down. Into a folder, also that of Google Drive, OneDrive or Dropbox, or directly into your Google Drive. On a new PC it brings everything back, and what could start a program there waits for your yes. Keys and sign-ins go along too, locked with a code that only you have. You add and take off what you want.
- New: two files hold it all. settings.json has everything that you have set or chosen, credentials.json your keys and sign-ins, locked. Copy them by hand or with one click on the page Backup, and bring them back in the same way, on any PC and without Google.
- New: a page for your scripts and for links between folders: on a button, when Windows or a game starts, when a game ends, once a day or once a week. A bin takes any of them off the list.
- New: a clip of the last seconds. Something happens, you press a button or say "save the clip", and the film is on your disk. No other program is needed. After an incident it can save itself.
- Quiet while racing covers all monitors now: nothing opens by itself while you drive, no window, no dialog and no notification, and Windows' own "Do not disturb" goes on with the game.
- New: one press starts your stream: garage cover, camera programs, OBS with the profile in which your stream is set up.
- Inputs is new: smooth lines for throttle, brake and steering, with gear, speed and your wheel beside them. With both feet off the pedals you see both lines, the brake right above the throttle. You choose the lines and how thick they are, and compare with your best lap or your optimum of the session, your best lap ever or a lap file. The page Target lap is gone: all of it stands there.
- Strategy ends where it has nothing more to say. The dark empty rows below are gone.
- The app starts with Windows when it is installed. General switches that off.
- In a replay only those overlays stay that you want in the garage.
- New overlay Dashboard: RPM, Inputs and Delta in one piece. How thick the bars of RPM and Delta are is up to you, there and in their own windows.
- Your engineer reads the sectors of the whole field: in which one you are weak, even or strong, where the car ahead and the one behind win their time, and while the track changes in which sector slicks or wets are quicker already. Ask him "how are my sectors?", also without an AI.
- What the AI of your engineer knows is a text that you can read and change: page Engineer, AI. It is new and much more about the race: sectors, rivals, slicks or wets, stops.
- iRacing's own setups car beside car: which GT3 has TC 3 in ringmeister? On the page Setup, Cars, and your engineer knows it too, also before a race.
- Every column of a table has two arrows that move it to the left or to the right.
- Standings and Relative can have Weather, Info and Fuel above or below their rows.
- Delta is there from your first lap on: it compares with the lap on which you came out of the pits, and with ~ it says so.
- Setups from shops can go into the folder of iRacing without the notes of the shop. Short names carry the weather, and there is one of each kind for a week, and its safe one.
- The manuals of all your iRacing cars come by themselves, not only that of the car you drive.
- RPM is red close to the limit and flashes over it.
- The menu is shorter: Race holds what comes before and after a race, all your races and their settings, and Look is a part of Overlays.
- Fixed: in a lone qualifying of iRacing, Relative, map and warnings showed cars that are not on your road.

## 0.1.0
- The first version: overlays, buttons and a talking race engineer for iRacing, Le Mans Ultimate and rFactor 2 in one small program.
