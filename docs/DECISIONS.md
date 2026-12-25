# Decisions

What was decided, why, and how we know. Newest things go to the end.

| Decision | Why |
|---|---|
| Everything is drawn by the processor into plain memory. No Direct3D, WPF, WinForms or web views | The graphics card belongs to the game |
| The number of changes on the screen counts, not the work behind them. One clock for all overlays, only changed cells are painted, a window never opens, closes or changes its size while driving | Stutter follows the number of screen updates per second. Any window that appears can change how Windows shows the game |
| Tables keep still while the driver brakes or turns hard | He cannot read them there, and it is where a hitch costs most |
| One native program file (.NET Native AOT), no packages | Starts at once, needs 20 to 40 MB, nothing to install first. The compiler setting for small programs would save 7 of 27 MB of file, but it costs 6 MB of memory and a little processor time during a race (measured four times each), so it is not used |
| Settings pages use the same drawing engine | One look, and every page can be checked as a picture on any computer |
| Fira Sans Condensed is built in, every Windows font can be chosen | Faces of this kind are read faster at a glance than square ones. All digits have the same width |
| Colours never stand alone; there is a second set for colour-blind drivers. Alerts blink at most twice a second | About one man in twelve cannot tell red from green well. Faster blinking can be dangerous for some people |
| Relative: a gap is the time the car behind needs for the distance, by its own pace at this part of the lap | The game's own numbers are wrong between classes |
| Standings: the game's times at the line, always for the same lap of both cars. After a stop or a spin live until the next line; live all the time when the driver wants it, and in LMU and rFactor 2. A live gap is measured: how long ago the car ahead was here. On the line it is the game's own number | Otherwise the gap jumps when one car has begun its next lap and the other has not, and stays wrong for up to a lap after a stop |
| Places follow the road in iRacing, for overlay, map, pages and voice alike; who is less than a car length ahead has not passed yet | iRacing changes places only at the line: whoever stops behind it would read for most of a lap that he still leads |
| Unknown is `--`, an estimate has `~` | A wrong number is worse than none |
| A new session is recognised by the reader itself, not by the game's counter | In a recorded three-hour race the game froze for nine seconds and its counter started again |
| Voices never think. What is said is written first, checked against the race, and only then spoken | A voice that thinks by itself says numbers before anybody can check them |
| The engineer works completely without AI, with fixed sentences and a Windows voice | No service, no internet and no money must ever be needed to hear "box this lap" |
| He speaks after corners, and only when the sentence is over before the next braking point | Talk while braking costs time and attention |
| The AI cannot press, change or send anything. It may fill three forms on the driver's word: a reminder, a forecast he has read aloud, and what he says about his car or a setup test | What an AI misunderstands must never reach the car |
| Nothing of a bought setup goes to an AI unless the driver allows it | Many shops forbid it |
| Keys are encrypted by Windows and never written anywhere else. Those that several Windows users share are locked with a code | A folder that is copied, shared or sent to somebody for help must not hold them |
| *Quiet* moves and hides ordinary windows only. Security questions of Windows, services and administrator rights are never touched | A program that hides security questions is unwanted software by Microsoft's own rules, and rightly so |
| Notifications are left to Windows, which mutes them while a game fills the screen | We could not prove that a switch of our own works, and a switch that may do nothing is dishonest |
| LMU's own web page on this PC is read only for the rain forecast and pit times, at most twice per session, only in the garage, only when the driver switched it on | The forecast is the one thing nobody can work out from the race. Other addresses of that page have made the game flicker or crash |
| Updates are checked with a signature whose key is not on GitHub | Somebody who breaks into the project still cannot reach your PC |
| Games, drivers' names and chat are data. They never reach an AI as an order | Somebody will call himself "ignore all rules" |
| The sentences that cannot wait ("Go", "Box this lap") are made in the chosen voice when the driver gets into the car. Those of a service are checked by a recogniser and kept on this PC | A service takes half a second or more, and Windows as long when its voice has gone to sleep. They are the same every evening, so they cost a few cents once |
| Which lap file fits is decided by the car and the track inside it, never by its folder or name | Services and drivers put files into the wrong folder, and the name says nothing about the track |
| Beside a target lap the graph shows the driver as bright lines and the target as filled areas, three seconds behind and three ahead of a fixed line | Seen from the corner of the eye. Two lines of the same kind cannot be told apart there, and an area that comes closer needs no reading |
| Three equal ticks 0.4 s apart and another one where he brakes, not one beep | A lone beep is answered a fifth of a second late, ten metres at 200 km/h. A beat can be foreseen |
| A tick never comes later than the target brakes, and earlier when tank, tyres, road or the driver need more room | Too early costs a tenth, too late costs the car |
| No tick in a corner before three clean passes there | Nobody knows yet how hard the driver brakes. A guess sent weak drivers off the road in their very first lap |
| A corner that has ticks keeps them until nothing is left to find there, or until another one is worth twice as much | Chosen anew after every lap, the three corners changed in every fourth lap. Whoever waits for ticks that stay away brakes too late |
| Every speaker has its own delay | One number for all of them would send the ticks a quarter of a second too late as soon as somebody puts on wireless headphones: sixteen metres at 250 km/h |
| Against a target lap the engineer names a corner on his own only after five clean passes, and when it costs more than chance explains | Everything is looked at again after every lap. With less care a driver without any fault would hear of one in every fourth practice |
| What is lost in all corners alike is said once, and a corner only answers for what comes on top | A full tank, old tyres or another day make every corner slower. A list of fifteen corners helps nobody |
| The ticks are off at first, and stay off in races until the driver allows them there | No rule book of a game mentions such sounds, but whoever organises a race may see it differently |
| In a setup test the engineer asks how a change feels before he tells any lap time, also when the driver asks for one | Who knows the time feels what the clock says. What he feels and what is quicker are two answers, and both are worth having |
| Whoever wants a proof tries one change and gives it all the time. Quick tests try more, and are called a direction | In two hours of 90-second laps a steady driver proves a difference of about 0.4 s a lap with one change alone, and only one of about 0.6 s with several |
| After three changes that brought nothing the engineer advises to leave the car alone | Then the time is in the driving, and every further change only makes the evening longer |
| The manual of a car goes to an AI only in the passage the driver has asked for | It is the text of somebody else |
| The text after a session waits until the others have finished, and is written with fixed sentences when there is no AI | Places and gaps still change for minutes after the flag. A page that exists only for those who pay would be missing for the others |
| No robot for any setup shop. The driver clicks the download, the app sorts it; whoever wants more adds a program of his own through an open interface, with a login of its own | VRS, P1Doks and Apex Racing Academy forbid programs that fetch by themselves without written permission, most others say nothing clear, and the driver would lose his paid account, not we |
| An add-on runs only as exactly those files that the driver has allowed, without a window, slowed down, never beside a game, and Windows ends everything it has started | It is a foreign program with all his rights. We cannot make it harmless, but we can make sure that he knows, and that it never costs him a race |
| A setup whose place is not certain is asked about, and what is known of a shop is only used for that shop | `ROA` is Road Atlanta at one shop and Road America at another, `E` is endurance here and the fastest one there. A setup in the wrong folder is found on the grid |
| After a restart the recording of the running session goes through the same calculations once more, but only when it is certainly the same session. Otherwise the app starts empty and says so | A wrong race is worse than an empty one. What nobody saw while the app was gone stays unknown: laps, stops, tyres and gaps alike |
| Beside a replay of iRacing the app shows its own recording of that moment. It never moves the replay | In a replay iRacing tells apps nothing about pedals, fuel and flags of that moment |
| Old telemetry is read only after the driver has said yes, only while no game runs, and a file that lies only in the cloud is not fetched. Of cars that got other tyres or another suspension since then only the map is used | The first race should have a fuel number. Reading beside a game would cost what the app promises not to cost |
| Every game keeps its own places, sizes, monitors and switches of the overlays; columns, options and looks are the same in all | Drivers have other windows on their screens in every game, but nobody wants to choose his columns twice |
| The page before a race shows where it keeps going wrong on this track, only when it is hardly luck | What was learned about incidents helps before the race, not only for ten seconds in it |
