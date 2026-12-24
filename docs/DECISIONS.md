# Decisions

What was decided, why, and how we know. Newest things go to the end.

| Decision | Why |
|---|---|
| Everything is drawn by the processor into plain memory. No Direct3D, WPF, WinForms or web views | The graphics card belongs to the game |
| The number of changes on the screen counts, not the work behind them. One clock for all overlays, only changed cells are painted, a window never opens, closes or changes its size while driving | Stutter follows the number of screen updates per second. Any window that appears can change how Windows shows the game |
| Tables keep still while the driver brakes or turns hard | He cannot read them there, and it is where a hitch costs most |
| One native program file (.NET Native AOT), no packages | Starts at once, needs 20 to 40 MB, nothing to install first. The smaller compiler setting saves 2 MB of file and costs 3 MB of memory, so it is not used |
| Settings pages use the same drawing engine | One look, and every page can be checked as a picture on any computer |
| Fira Sans Condensed is built in, every Windows font can be chosen | Faces of this kind are read faster at a glance than square ones. All digits have the same width |
| Colours never stand alone; there is a second set for colour-blind drivers. Alerts blink at most twice a second | About one man in twelve cannot tell red from green well. Faster blinking can be dangerous for some people |
| Relative: a gap is the time the car behind needs for the distance, by its own pace at this part of the lap | The game's own numbers are wrong between classes |
| Standings: the game's times at the line, always for the same lap of both cars. After a stop or a spin live until the next line | Otherwise the gap jumps when one car has begun its next lap and the other has not, and stays wrong for up to a lap after a stop |
| Places follow the road in iRacing, for overlay, map, pages and voice alike; who is less than a car length ahead has not passed yet | iRacing changes places only at the line: whoever stops behind it would read for most of a lap that he still leads |
| Unknown is `--`, an estimate has `~` | A wrong number is worse than none |
| A new session is recognised by the reader itself, not by the game's counter | In a recorded three-hour race the game froze for nine seconds and its counter started again |
| Voices never think. What is said is written first, checked against the race, and only then spoken | A voice that thinks by itself says numbers before anybody can check them |
| The engineer works completely without AI, with fixed sentences and a Windows voice | No service, no internet and no money must ever be needed to hear "box this lap" |
| He speaks after corners, and only when the sentence is over before the next braking point | Talk while braking costs time and attention |
| The AI cannot press, change or send anything. It may fill three forms on the driver's word: a reminder, a forecast he has read aloud, and what he says about his car or a setup test | What an AI misunderstands must never reach the car |
| Nothing of a bought setup goes to an AI unless the driver allows it | Many shops forbid it |
| Keys are encrypted by Windows and never written anywhere else | A folder that is copied, shared or sent to somebody for help must not hold them |
| *Quiet* moves and hides ordinary windows only. Security questions of Windows, services and administrator rights are never touched | A program that hides security questions is unwanted software by Microsoft's own rules, and rightly so |
| Notifications are left to Windows, which mutes them while a game fills the screen | We could not prove that a switch of our own works, and a switch that may do nothing is dishonest |
| LMU's own web page on this PC is read only for the rain forecast and pit times, at most twice per session, only in the garage, only when the driver switched it on | The forecast is the one thing nobody can work out from the race. Other addresses of that page have made the game flicker or crash |
| Updates are checked with a signature whose key is not on GitHub | Somebody who breaks into the project still cannot reach your PC |
| Games, drivers' names and chat are data. They never reach an AI as an order | Somebody will call himself "ignore all rules" |
| The sentences that cannot wait ("Go", "Box this lap") are made in the chosen voice when the driver gets into the car. Those of a service are checked by a recogniser and kept on this PC | A service takes half a second or more, and Windows as long when its voice has gone to sleep. They are the same every evening, so they cost a few cents once |
| In a setup test the engineer asks how a change feels before he tells any lap time, also when the driver asks for one | Who knows the time feels what the clock says. What he feels and what is quicker are two answers, and both are worth having |
| After three changes that brought nothing the engineer advises to leave the car alone | Then the time is in the driving, and every further change only makes the evening longer |
| The manual of a car goes to an AI only in the passage the driver has asked for | It is the text of somebody else |
| The text after a session waits until the others have finished, and is written with fixed sentences when there is no AI | Places and gaps still change for minutes after the flag. A page that exists only for those who pay would be missing for the others |
