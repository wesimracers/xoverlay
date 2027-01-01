# Guide

You do not have to read this. Start the app, answer a few short questions and drive. Come back when you want to know more.

- [Start](#start)
- [Reading the numbers](#reading-the-numbers)
- [Overlays](#overlays)
- [A lap to compare with](#a-lap-to-compare-with)
- [The engineer](#the-engineer)
- [Setups](#setups)
- [Buttons](#buttons)
- [Before and after a race](#before-and-after-a-race)
- [Quiet while racing](#quiet-while-racing)
- [Clip of the last seconds](#clip-of-the-last-seconds)
- [Stream, phone and door](#stream-phone-and-door)
- [Chat and heart rate](#chat-and-heart-rate)
- [Backup](#backup)
- [Scripts and links](#scripts-and-links)
- [Where your files are](#where-your-files-are)
- [Sharing a PC](#sharing-a-pc)
- [When something is wrong](#when-something-is-wrong)

## Start

Download `wesimracers.exe` and start it. It asks whether to install itself for your Windows account; no administrator rights are needed. You can also just run it from where it is. With an empty file `portable.txt` beside it, everything it keeps stays in that folder too, for example on a stick.

| Game | What it needs |
|---|---|
| iRacing | Nothing |
| Le Mans Ultimate | Settings, Gameplay, *Enable Plugins*. Then start LMU again |
| rFactor 2 | The free plugin `rFactor2SharedMemoryMapPlugin64.dll` in `Bin64\Plugins`. The app says so when it is missing |

Drive in a window without a border. In exclusive full screen no overlay of any program can be seen.

**You used Overlay Manager or InputForge?** The first start finds their settings and offers to bring them along: overlays, columns, fuel rules, marked drivers, buttons, profiles and layers. The old files are only read. Close the old apps before you race, or everything happens twice.

**You have telemetry files of iRacing or Le Mans Ultimate?** The first start asks whether it may read them. Then the app knows your fuel use, the corners and the map before your first race. It reads the newest drives of every car and track, bit by bit and only while no game runs. The switch is under *General*, *Learn from my old telemetry*.

Installed, it starts with Windows and sleeps until a game runs; *General* switches that off. The app lives beside the Windows clock, perhaps behind the small arrow. Click its sign and the window opens where you closed it last, on the same screen; right-click it to quit. The arrow beside the name goes back to the page before, like Alt+Left and the back button of a mouse.

## Reading the numbers

**Grey is normal, colour means something.** A quiet screen is a good screen.

| You see | It means |
|---|---|
| `--` | Not known. The app never shows a guess as a fact |
| `~2.7` | An estimate |
| Blue `+3.1` | He is a lap behind you |
| Red `−2.3` | He is a lap ahead of you: let him go |
| The stripe on the left edge | The class: full, dashed or dotted, so it can be told apart without colours |
| `13/38` | You are in lap 13 and will have done 38 at the finish. In a race over time the 38 follows your pace, the leader's pace and the clock |
| `L24` and `~6L` | Lap 24, and about six laps from now |
| `!` beside a name | You marked this driver |
| `HOLD 35 s / 53 s` | Nobody to fight: 35 s to the car ahead, 53 s to the one behind, everybody's stops counted. `PUSH` says why, `SAVE` how much |
| `NET ~P5` | Your place once everybody has made his stops |
| `SET TO 47 %` | In Le Mans Ultimate: what to set in its pit menu. It asks what shall be in the car after the stop, not what to add. The number beside FUEL, `0.97`, is the fuel ratio with which fuel and energy end together |
| `NRG` 61% | Le Mans Ultimate: the virtual energy this car has left, grey when that is some seconds old |
| `TAP` say again | What a short press of your talk button does now |

**Relative** counts the seconds as iRacing's own Relative (F3) does: what your own car needs for the way between you and the other one, whoever is in front and whatever he drives. So both boxes show the same number. A GTP that stands 3.0 s behind your GT3 is there a little sooner than that; when it really arrives is what the traffic line and the engineer tell you.

**Standings** is the same table in the car and out of it: your class with the first places and the cars around you, and below it the first cars of every other class under a heading of their own. How many rows each part has is your choice. In a race the table stands still: when your own car crosses the start/finish line, places, GAP and INT of all cars are measured in that one moment, and nothing moves until you come there again. LAST, tyres, PIT and the like come as they happen. While you stand in the pits or watch, the first car of your class sets the beat. If you would rather see it move all the time, choose *All the time* on the page *Race*.

Green and red look the same to you? *Overlays*, *Look* has a five-second check and a second set of colours.

## Overlays

*Move overlays on screen* shows those that are on: drag them to where you want them, then press *Done moving*. Pull a corner to make one larger or smaller, pull an edge to give it more or less room: everything in it is drawn for that size. A double click brings the start size back.

On the page *Overlays* a click on a name shows what else can be changed, with the same sizes as numbers. 100 % is the size it starts with. Tables have columns you can switch on, move and rename: every column that is shown has two arrows that move it to the left or to the right, or you drag its heading in the picture. And *Space between columns* says how many pixels stand between them. *Look* makes all overlays larger or smaller at once.

Every bar has its number in a box beside it, on all pages: move the bar for a rough value, or click the number, type the exact one and press Enter.

| Overlay | It answers |
|---|---|
| Relative | Who is near you on the road: fight or let go? |
| Standings | Where are you in your class, and who decides your race? |
| Fuel | Do you make it to the finish, and what do you put in? |
| Info | How long is it still, and how close is a penalty? |
| Weather | What does the track do, and is it time for other tyres? |
| Compare | Where on the lap do you lose time against the others? |
| Sectors | Your own sectors: which one was good, and how far off is the rest? |
| Tyres | Are your tyres hot, cold or worn? |
| Damage | Where was your car hit? |
| Strategy | When do you stop, and where do you come back? |
| Map | Where is everybody, and where is it wet or slippery? |
| Engineer | What did he say, and what does he propose? |
| Now | The one thing that matters in this minute |
| Alerts | One warning at a time, the most important first |
| Side bars | Is somebody beside you, or coming up fast behind you? |
| Dashboard | RPM, Inputs and Delta in one piece, to place and to size at once |
| RPM | When to shift, from the corner of your eye. Close to the limit all of it is red, over the limit it flashes |
| Delta | Faster or slower than your best lap? With ~ it is compared with another lap than your best: none has counted yet, so it is the one on which you came out of the pits, or you drove it before the app was there |
| Inputs | Your pedals and your steering wheel as lines, beside your best lap or a lap file, with gear, speed and the wheel itself |
| Wind | Where does the wind push the car? The pointer is yellow above 10 km/h and red above 15 |
| Chat, Heart rate | What viewers write, and your pulse |

**Now** is the special one. It shows nothing until something matters: a faster class coming, your box, a slippery corner, a duel, the stop window. One thing at a time.

**Damage** shows your car from above. In Le Mans Ultimate and rFactor 2 the game says where the car was hit and how bad the dent is: a touch without a dent shows nothing. iRacing does not say it, so there the app measures where the car was hit. Yellow is light, red is hard. A wheel is red when its tyre is flat or the wheel is gone (Le Mans Ultimate and rFactor 2), and yellow or red when it is bent: no game says that, so the app compares how you hold the steering wheel on straights before and after the hit. After a repair the car is clean again.

**The sound of Alerts** comes once for each car that stands on the road less than five seconds ahead. *How loud* is its own volume, and you hear it when you change it.

**The map** of every layout that you have driven is kept and is there at once the next time. Should a game call two layouts by one name, both are kept, and while you drive the app takes the one that fits to your way. It has the numbers of the turns, the same ones that the engineer says. They are there after the first lap that anybody has driven, also while you still stand in your box. On a track that the app does not know they are counted from the start line, on an oval from 1 to 4 as everybody does, and at the Nordschleife only every fifth turn has one. Do drivers there count otherwise? Say it right after the corner: "Call this corner turn five." The numbers behind it follow.

**One overlay in another.** *Dashboard* shows RPM above your pedals and the delta below them, or as you like it. *Standings* and *Relative* can have *Fuel*, *Info* and *Weather* above or below their rows: choose it on their pages. Two or three of them on the same side stand side by side, or one below the other if you prefer that, and each has the size of its letters there, from half to two and a half times those of the table. What such a guest shows is set on its own page and counts in both places. *Thickness of RPM* and *Thickness of Delta* make the two bars of *Dashboard* as thin or as thick as you like, and *Thickness of the bar* does the same for the windows *RPM* and *Delta*. Without *The number* Delta is only a bar. Its own window goes then, because you do not need it twice.

**The column BEST** of *Standings* and *Relative* takes every lap that somebody has driven, the invalid ones too, so you see how quick he really is. *Laps for BEST*, *Only valid* shows what the game itself counts, and crosses out a best lap that it does not take. The order of the table and the gaps are always those of the game.

**Tables keep still while you brake or turn hard.** You cannot read them there anyway, and every changed picture costs the game time. Alerts, flags, RPM and the map never wait.

**Every game keeps its own places.** The second game begins with a copy of the places in your first one; what you move, resize or switch off there stays there. Columns and options are the same in all games. The choice at the top of the page *Overlays* shows which game you are looking at. Choose the other one there to prepare its places before you start it.

**Another layout for a car or a session:** *Overlays*, *Own layout for a car or session*. It switches by itself, or with a button.

**Tyre wear in iRacing:** the game tells it only in the pits. The app learns how fast each compound wears for you, dry and on a drying track, and estimates the rest. That is why it says `~`.

## A lap to compare with

*Overlays*, *Inputs*, *Compare with*: your best lap of this session, your optimum of this session (your best sectors in one lap), your best lap here from any evening, or a lap file, for example one of VRS. With a file you choose right below which one; *Always the fastest lap* needs no choice. *Dashboard* shows the same lap, because its middle is *Inputs*.

There is nothing to set up for files. When you get into a car, the app looks at the lap files (`.blap`) in iRacing's folders that belong to this car on this track. It goes by what stands in the file, because folders and names are often wrong. *Add a file* takes one from somewhere else.

**What you see:** the overlay has a line for "now". Left of it are your own throttle (green), brake (red) and steering wheel (white, up is left) as thick lines, and beside them, thinner, what the other lap did at the same places. On the right its next three seconds run towards you: when the red reaches the line, that lap brakes. The number beside a braking point is the gear for the corner. You choose which lines you want, of yourself and of the other lap, how thick they are and how many seconds you see. There is no steering wheel in a lap file. The app learns from your own driving how far your wheel is turned when the car turns like that, and draws its line there.

**Where your time is:** after three clean laps the same page shows, further down, which corners cost most and why, and how much is missing everywhere because of fuel and tyres.

**Your own names for corners:** open a corner there and write what you call it, or say it right after you have driven it: "Call this corner Karussell." From then on all pages and the engineer call it so, and he knows it when you ask "What about Karussell?" Where drivers count otherwise than the app you can write a number too.

**To hear it:** *Ticks before the braking point*, further down on the same page: three ticks, and a fourth one where you brake. They come after three clean laps, begin near your own braking point and move a little towards the other lap's each time you manage it, never further than you and your car can do today. They are silent in the pits, behind another car, under yellow, on a wet road, and in races unless you allow them there. A wheel button can switch them. *Let me hear it* also helps to set headphones right: those with Bluetooth are late. The app remembers it for every speaker.

**The engineer** knows the lap too. In practice he tells you on the straight when one corner clearly costs you time, with the reason: "Three tenths in turn five. The target brakes ten metres later." Ask him where you are losing time, how the target takes a corner, or how you compare.

**A lap from a service is not yours.** Like a bought setup, nothing of it goes to an AI unless you allow it after reading the rules of the service, and your viewers do not see it. Until then the engineer speaks of it with the voice of Windows.

## The engineer

**Without any key** he tells you what you must know, with a Windows voice and without internet. He answers buttons too: give them jobs like "Ask: fuel" or "Tell me when I can drink". And what he shall tell you in every race, for example when the car behind is within two seconds, you choose under *Before the race*.

**Talk with him for free.** The page *Engineer* begins with one line that says what comes next, with the button for it. First *Get his free ears*, once 500 MB: from then on he hears you on this PC, without a key and without internet, and your voice stays here. Then *Choose the button* you hold to talk, on your wheel or the keyboard; it stands on the page *Buttons* too. Then hold it and say something: the page shows what he has understood, and he answers with his voice, no game has to run. In the car it works the same way. When something is missing he says so as soon as you hold the button. You can answer his questions with the word "yes". What a short tap of the button does now stands beside his words, `TAP confirm` for example. He knows about 300 ways to ask for fuel, gaps, tyres, stops, weather and more by heart. Without an AI he also answers "How am I doing?", "Should I push?", "When should I stop?", "Is he faster than me?", "Can I catch him?", "Should I change tyres?", "How much time do I lose in the pits?" or "Has the leader stopped?" with what stands in the data, and he says so when he does not know it; "how am I doing?" can be put on a button of its own too.

- Say a few words, not one: "How is my fuel?" is understood better than "Fuel?". When he is not sure what he has heard, he asks again.
- Portuguese from Portugal he understands worse than the other languages.
- If you got his ears with an earlier version, the page offers better ones. He understands more with them, above all when you mumble or speak English with an accent. The former ones may stay: remove the better ones, and he uses them again.
- While you drive the ears need about 650 MB of memory. Some minutes after the session they give it back, and at once when a game needs it: then he says that he does not hear you.

**With a key** you can ask him anything. Paste it on the page *Engineer*; the app sees whose it is. He goes on with the free Windows voice until you choose another one beside the key. What he does not know by heart the AI thinks about. Claude only thinks: with that key alone he does not hear you, so he needs his free ears too.

| Service | Thinks | Listens | Speaks |
|---|---|---|---|
| ChatGPT | yes, also with your ChatGPT plan instead of a key | yes | yes |
| Claude | yes | – | – |
| Gemini | yes | yes | yes |
| Grok | yes | yes | yes |
| Free ears and Windows | – | yes | yes |

Only OpenAI lets an app like this one use the plan you already pay; Claude, Gemini and Grok need a key. You can mix them: one speaks, another thinks. You pay the company directly. The page shows what a session costs, usually some cents to about a dollar, and you can set a limit. With Claude Sonnet an answer cost 1 to 1.5 cents in a measured trial, and once in an hour 6 more for all that he knows about setups and driving. When the limit is reached he goes on with fixed sentences and the Windows voice.

**Which AI thinks, and how hard**, you choose on the page *Engineer* under *His brain*: the company, the model, the effort, and for models that can do it an answer without thinking, or a faster one for more money. Sonnet and Opus always think before they speak: *Little* keeps that as short as they can. It starts with the middle model of the company at medium effort. Below it stands what an answer really takes and costs. When a company takes your model away, its usual one answers, and the page says so. *Another AI while I drive* is for a quicker one at the wheel. The workshop uses the same AI until you choose another one there.

**What he knows about races and cars.** With a key he has a handbook before him in every talk: what to watch in a race, how to read sectors, rivals and tyres, how to find the cause first when the car does not do what you want, what to turn against what, how to work through an evening, what is different in a Porsche, a prototype or a touring car, in iRacing and in Le Mans Ultimate. Beside it lies a sheet of the car you are in, for more than a hundred cars: what can be set on it, whether a higher number is more or less of it, and what can be turned from the seat or at a stop. Where nobody knows which way a number goes he says so. When you want to try what he proposes, say "let's try it": he leads you through exactly that change and asks after two laps how it is. He asks too when you have changed something by yourself after his advice.

**You can change what he knows.** Page *Engineer*, *AI*: there you read the whole text, chapter by chapter. *Change the text* opens it in your editor, the file `ai\AGENTS.md` beside your settings. What you save counts from the next question on. When the app is updated yours stays, and *Back to the original* brings the first one back.

**He remembers what you tell him to.** "Remember that I brake with the left foot." "From now on, never speak about the car behind me." It stands on the page *Engineer* under *What he shall always know*, where you can write and delete it too, and he keeps to it in every talk. "Forget that" takes it out again. It needs a key: without an AI nobody would read it.

**He speaks after corners**, never over braking, and only when the whole sentence fits before the next braking point. How long he waits after a corner is up to you. *Quiet*, *Normal* and *Talkative* decide how much he says on his own: only what is important and a word after your best laps; in practice something after every lap and in a race about two calls a lap when there is something to tell; or everything he has, so in a race also the time of every lap and the gaps more often. "Not this again" switches one kind of call off. Say "not now", and he is quiet for three minutes; "be quiet" holds until you say "talk to me". When he calls you in and you want to stay out, say "one more lap": he does not ask twice.

**He works on your lap with you.** In practice he says after every lap what it was and which one corner cost you most: "Twenty-seven seven, two tenths off. Turn four: you brake early." On the straight before that corner he reminds you: "Turn four now, ten metres later." Where there is no quiet moment before it you hear it one corner earlier: "After this one, turn eight: let it roll." And behind it: "Better. That's a tenth." He stays with one corner until it works, for three tries. You need no target lap for that: he compares with the best you have done there yourself. "Not this again" ends it for that corner.

**He reads the sectors of everybody.** Ask "How are my sectors?" and he says where you are strong and where you are weak against your class, with the seconds. It rests on your last five clean laps against the usual laps of the others on the same tyres. While the track dries or gets wet he tells you by himself in which sector the other tyres are quicker already and in which not yet: that is a lap or two before the lap times show it. With an AI you can go on asking: "Where does he catch me?", "Who has changed to slicks, and does it pay?"

**He finds your lost time in a race too.** About every third lap he picks one corner. From the positions of all cars he also works out where the three best of your class are quicker, and names the two places that cost you most: "You lose half a second to the leaders, in turn three and after turn nine." And he tells you how far the next car is and what becomes of it: "One point four to the car ahead, you take three tenths a lap." When your place has changed and nobody has said anything for a lap, he tells you that too. "Where am I losing time?" gets the answer at any moment. When the track dries or gets wet he also tells you who of your class is the first on the other tyres.

**What he says about your race is checked** against the data before you hear it. A wrong number is put right, and a sentence that the data prove wrong is not spoken. Advice, reasons and estimates are his own, as with every engineer: ask him how sure he is. *Why? Show the numbers* puts on the screen what a sentence rests on.

Good things to try:

- "What if I stop now?" · "Can I skip a stop?" · "When do I catch him?"
- "Remind me to change the brake bias in three laps." · "Tell me when the gap is under two seconds." · "Tell me when there are ten laps left."
- "Stop the gap updates." · "No more about the tyres."
- "Careful from ten incident points." He holds you to your own rules.
- "What did I miss?" after a stop, "What was that?" after a moment.
- *Mark this moment*: it stands under *Race*, *After*, with the time at which iRacing's replay shows it. OBS and Twitch can mark it too (page *Chat*).

**In the pits (iRacing):** he proposes fuel and tyres, you press *Confirm* or say yes, the app sets it, and he says "set" only when the game shows it. Without a button for that he just tells you the numbers. If you come in with too little for the flag, he says so on your way to the pits and once more in the lane. The game's own Auto Fuel can put its amount back after you have confirmed; he tells you when it does. Switch it off if his number shall count.

**Order your stop by voice (iRacing).** Hold the talk button at any time and say what you want:

- "Twenty litres, no tyres." · "Fuel to the end." · "Fuel for ten laps." · "Five gallons." · "Fill it up."
- "Left side tyres only." · "Just the fronts." · "All four, wets." · "Clean the windscreen." · "No repairs."
- "Cancel the stop." · And a moment later: "Make it thirty." · "And no tyres."

He says it back in one short sentence and asks. Say "yes" or press *Confirm* within ten seconds, and it is set; "No, thirty" changes it, and everything else drops it. "Yes, but" is no yes, and a short tap only brings his question again. As long as he waits for your word `SAY yes` stands under the order on the screen. What you do not name stays as you have it in the game. He tells you once when it is more than your tank holds, more than the race needs, or not enough for the flag, and still does what you want. When he was not sure what he has heard, he asks a second time. It works with the free ears, without any AI, in all languages. Le Mans Ultimate and rFactor 2 take no such orders, and there he says so.

He speaks English, Portuguese (Brazil and Portugal) and Spanish (Spain and Latin America), as a calm professional, a motivator or a tough coach.

He answers in the language you speak to him and goes on in it, when he has a voice for it. Your choice under *Language* moves along. *Answer in the language I speak* switches that off.

A Windows in English has only English voices, and one of those reads Portuguese with a foreign accent. On the page *Engineer*, below *How he talks*, the button *Install* lets Windows put in Microsoft's free voices, all in one go. Windows asks once whether it may.

**iRacing and AI:** iRacing's terms name AI tools among the forbidden ones and do not say what is meant. This engineer reads, calculates and talks, as spotter programs have done for years. He never drives and never touches the controls of your car; iRacing's pit menu he sets only after your yes. Nobody has an official answer, so the choice is yours, and the app asks you once before he speaks. Car numbers instead of names are the careful choice: the switch is on the same page.

## Setups

Get into a car once, and its setup stands on the page *Setup*. From then on every clean lap in practice counts.

**A test evening:** say what bothers you, how long you will drive, and whether it shall be quick or thorough. You get a plan that says before the first lap what it can prove: "This can prove 0.5 s a lap". Then you drive, first the old setup, then the new one, then the old one again. After each run you say how it felt, with a button; only then do you see the times. Until then the overlays keep yours back too: `LATER` stands in their place. After three clear comparisons in a car, on any tracks, *Results* also says which kind of setup was the better one for a race: the one with more or the one with less understeer.

**Or let the engineer begin.** After three clean laps in practice he asks how the car feels: "Does it push, or does the rear step out?" Tell him, and when you are in the pits he has one thing for you to try: what to turn, how many clicks, and what it is good for. Two laps later he asks whether it is better. If it is, it stays, and he offers one step more of the same, until it is one too many, and then the next thing; say "something else", and the next thing comes at once. If it is no better, it comes off again. "It's fine", "not now" or "be quiet" ends it for this session, and you can come to him at any time: "It pushes on the way out." On a bought setup it works the same way, with the voice of Windows.

**With a fixed setup** the brake bias is all that you may change, so he speaks of nothing else: no TC, no ABS. He says so once, asks how the car feels, and then names the bias, from which number to which, while you drive. The two numbers stay on his small card until you have turned it. Two laps later he asks. What did not help goes back, and what has to go back stands on the card until you have turned it.

**Or ask him for a real test:** "Let's test the setup, I have 45 minutes." He asks one short question, puts the changes that are worth trying on the screen, sees in iRacing what you have really turned, and leads you through the runs. The buttons for tests and *Confirm* answer him too. So all of it works without any AI, and without a microphone when you begin it on the page *Setup*. A quick test takes two or three laps for each change and shows a direction; for a proof he needs more, and says how many. Change your mind whenever you like: "Skip this one." "No, the front." "One moment." "Stop the test." At the end he tells you what to keep, and what has to go on the car again for it. In a race he names only what you can turn from the seat, and what your crew can change at the next stop: in iRacing the wing and both anti-roll bars of a GT3 or a Porsche Cup, and the wing and the dive planes of LMP2 and LMP3.

**He learns your words.** Say "The car feels sleepy", and in the garage he asks once what you mean by it. From then on he knows it, in a race too, and an AI reads it as you mean it. "No, I mean the rear slides" puts him right. Your words stand on the page *Setup*, *Results*, where you can also add and remove them.

**He never calls something proven that is not.** Before that he says "leans better", "likely better" or "too early", and how many laps are missing. Too little, too different or too much traffic is told as it is. Laps from another evening count too, and a crash of the PC costs you none.

**iRacing's own setups, car beside car:** *Setup*, *Cars*. The game shows the values of a setup only while it is on the car. Load one of its own, *fixed* or *ringmeister* for example, and from then on it stands there with TC, ABS, brake bias and wing, beside the same setup in all your other cars. What stands in your old telemetry files is read once. A date in yellow means that iRacing has had an update since. Your engineer knows it too, also before a race: "Which cars have TC 3 in ringmeister?"

**Ride heights:** *Setup*, *Laps* shows every lap of your newest drives out of the telemetry files of your games, how low the car was at each wheel, and how far that is from what is best for this car. iRacing shows it nowhere else.

**One corner:** two gears or two braking points in one corner, tested against each other in eight laps. Just ask him in practice: "Second or third gear in turn five?"

**Bought setups:** say where the setup on your car comes from; for older ones one answer counts for a whole folder. Nothing of a bought setup goes to an AI, not even a difference, unless you allow it after reading the rules of the shop. He still helps with how it feels and how fast it is, and what you could turn on it you hear in the voice of Windows.

**Setups from shops** (*Setup*, *Shops*): click a download at your shop, and the app puts a copy into the folder of the right car and track, for iRacing and Le Mans Ultimate, also out of zips. *Without notes* leaves out what the shop has written into the notes of an iRacing setup; your download keeps them. When it is not sure it asks, never guesses, and remembers your answer. It only ever adds files: nothing that is there is replaced or removed, a newer one of the same name gets the date behind it, and *Undo* takes back what the app has added, unless you have changed it since. What lay in your downloads before stays as it is until you want that sorted too. With *Short names* the files are called like `R_261222_F67_MOSTLY_CLOUDY_H71_W10`: race, week of 22 December, made for 67 °F, mostly cloudy, 71 % humidity and wind from the west with 10 mph. The weather stands there when the shop writes it into the notes, as VRS does. There is one of each kind (R, RW, E, EW, Q, QW) for a week, and its safe one with `_SAFE` behind the name; of several the one with the higher number. The others stay in your downloads. Files that are called only R, RW, E, EW, Q or QW are yours: they are never compared, renamed or replaced. Name your shops, and *Home* reminds you of them when a new race week begins on Tuesday. The app itself never visits a shop and asks for no login: VRS and others forbid that. Whoever wants it all the same, with their permission, can add a small program for it, written by himself, a friend or any AI: [Setups from shops](SHOPS.md).

**On the grid** the engineer and the overlay *Now* tell you when the qualifying setup is still on the car, the one for a wet track in the dry, or one from before an update that has changed this car. They know that only from the name of the file, so they are silent when the name does not say it (a week like `261215` or a season like `26S4` is enough), or when you have changed the setup since.

**Manuals:** for iRacing the app fetches the manual of the car you drive from iRacing's public pages, and while no game runs those of all cars that you have setups of, one a minute. It looks for new ones about once a week, and you can add PDFs of your own. They stay on your PC. Ask "What does the manual say about the third spring?" and the passage stands on your screen, with its page.

He gives no advice on tyre pressures.

## Buttons

Press a button on the page *Buttons* and give it a job: keys for the game, something in this app, a program, a text, the mouse, another profile. Short, long and double presses can do different things.

- **Second jobs:** hold one button, and others get a second job, like Shift on a keyboard.
- **Profiles** switch by game, by car or by hand.
- **Worn buttons** that report twice are heard once. Quick turns of a knob are all counted.

A game sees your button too, so take a free one. Nothing is ever sent to a game while you type in another window.

## Before and after a race

**Before the race** (*Race*, *Before*) says what the app knows about this car on this track and what it would still like to know, with the shortest way to find out. It proposes up to three plans with letters. The letters stay for the whole race; only the laps move. Le Mans Ultimate and rFactor 2 say how long a race is only when it has begun, so there the plans come at the green flag. *Where it keeps going wrong* shows the places that cost you incident points again and again on this track, and what these moments have in common: cold tyres, a car close, a kerb. You can also make rules with yourself, with a cool head.

**After the race** (*Race*, *After*) shows where every second went against the winner of your class: normal laps, slow laps, stops, laps in and out. Every line adds up to the gap. You see which of the engineer's forecasts came true, and whether the game ran smoothly.

**A summary of every session** of more than ten laps stands under *Race*, *All races*, and as a text in the folder `summaries`: what was good, where the time is, what went wrong, and one or two things for next time. With an AI the engineer writes it freely, without one in plain sentences. The switch is on the page *Setup*.

**One small file for every race** lies in the folder `races_summary`, named by the number that iRacing gives the race. In it the engineer writes at most 200 words for the next time here, one to three things to do, how the car was and what the weather did. Beside them stand the numbers: result, pace, fuel, stops, and your incidents turn by turn. What happens just before a turn or just after it counts for that turn. Where turn follows turn, the border is where you brake or lift for the next one. Before the next race on that track the engineer knows these files.

**Ask about any race**, also weeks later: type your question under *Race*, *All races* or *After*. "Where did I lose the most?" "Was my second stop slow?" This needs an AI.

**All races** keeps every session with everybody who was there. A driver can be marked and gets a `!` beside the name the next time. *Copy without names* makes a file you can pass on.

**The app crashed, or you did?** Start it again. It finds the race and goes on where it was: laps, stops, fuel use, plan, reminders, incident points. What happened while it was gone it does not know, and says `--` instead of a guess. When it is not sure that it is the same race it starts empty, and *Home* says why.

**A saved replay (iRacing):** open one, and every overlay with *Show in the garage* follows it, at any speed, wound back or paused: relative, standings, map, laps and weather of that moment, with revs and pedals of the driver who saved it. All others stay away, so you see the picture. Switch it on for more of them when you want to try the app without a race, or have the overlays in a video. Fuel, tyres and flags are in no replay, so *Fuel*, *Tyres* and *Strategy* stay away. How long the race still lasts is told once you have played it over the green flag.

**Pause the replay and ask (iRacing):** while you look at a replay in a running session, the screen is as in the garage: only what is set to *Show in the garage*. But the engineer knows the moment in the picture and answers about it: "Why did I lose time here?" *After the race* lists the moments you marked with the session time at which you find them. The app never moves the replay.

## Quiet while racing

While a game is in front nothing opens by itself, on none of your monitors: windows, dialogs and notifications of other programs and of Windows are hidden and come back when you stop. What stood on another monitor before stays there, and what you open yourself, with the mouse, a key or a button of your wheel, is welcome. The page lists what wanted to interrupt you and what usually causes it. Programs you need can be allowed. *On every monitor* off means: only what lies over the game.

**Windows' own "Do not disturb"** is switched on when a game starts, and stands as you had it when the game has ended, also after a crash. Microsoft describes no way for a program to do that. Where Windows does not take it, the page says so, and notifications are hidden all the same. You find them afterwards with the Windows key and N.

Two things stay. Questions of Windows about security, passwords and administrator rights are never touched; when one about administrator rights has come during a race, the list says so and what usually causes it. And a program that runs with administrator rights cannot be hidden by one that does not.

## Clip of the last seconds

*Stream and phone*, *Film the last seconds*. While a game has a session your graphics card films the screen, and the last 30 seconds stay in memory. Something happens, you press a button, and the film of it lies in your folder *Videos*, *wesimracers*, with the date, the time and the track in its name. The engineer does it too: "Save the clip."

- **Choose the button** right there. A key works as well, also one that another program presses for you, for example F13 from JoyToKey.
- **What it films:** everything on that screen, with your overlays, and what the PC plays. *Screen* chooses another monitor, and *Part of the screen* takes a part of it: the middle third when Windows takes your three monitors for one wide screen, or a part of your own with its place and size in dots. Your microphone only when you want that. 15 seconds to two minutes, 30 or 60 pictures a second.
- **After an incident too:** in a race a clip then saves itself some seconds after your incident points went up. It shows how it came to that, and what came of it.
- **What it costs:** a part of the graphics card that games do not use, and memory: about 200 MB for 30 seconds on a screen of 3440 x 1440, half of it for the driver of the card. The page says how much it is on yours.
- **It does not film?** The page says why. It needs a graphics card that can make films, as nearly all of NVIDIA, AMD and Intel can, with the driver of its maker. The editions N of Windows need the *Media Feature Pack* from the optional features.

You had OBS only for this? Then you do not need it any more.

## Stream, phone and door

Everything comes from your own PC, nothing goes to the internet.

- **Start your stream with one press:** *Start my stream*, here or on a button of your wheel. The garage cover goes on, then come the programs that you have set to *When I start my stream* on the page *Scripts* (Streamfog, your camera), and a few seconds later OBS, which goes live with the scene it had the last time and with the profile in which your stream is set up. *Profile in OBS* chooses another one. So camera, places and overlays are as you have set them up there. When OBS is open already the app asks it to go live; for that its WebSocket server has to be on (page *Chat*, marks in your stream).
- **What viewers get of the game:** three monitors side by side are a stripe that nobody can watch. Choose *The middle third* or *A part of my own*, and the app cuts the source that shows the game in OBS to it when your stream starts, so that it fills the picture. *Set it in OBS now* does it at once, and *All of it* puts the source back as it stood before. For this the app talks to OBS: *Chat*, *Marks in your stream*, *OBS Studio*.
- **Overlays for viewers:** a set of their own, with own columns, transparent, and as large as you like: yours are far too small on a phone. Switch on *Overlays in OBS*, choose them, open OBS with the scene of your stream and press *Put them in*. Each one becomes a box there that you move and pull like your camera, below the garage cover. Press it again after you have added one: what is there already stays where it is. For this the app talks to OBS (*Chat*, *Marks in your stream*, *OBS Studio*); without that, copy the addresses into browser sources. *Keep my own overlays off the stream* hides those on your screen from OBS, and from your clips and screenshots too. It needs Windows 10 from 2020 or later. *Keep my strategy secret* removes fuel, stops and plans, because rivals may be watching.
- **Garage cover:** hides your setup from viewers while the garage is open, and whenever the app is not sure.
- **Pit wall:** several overlays on a phone or tablet. Scan the code. It can only look.
- **Door sign:** an old phone on your door shows *Racing, free at about 21:48*, or *Short break in 9 min* before a stop.

## Chat and heart rate

Twitch, YouTube and Discord in one overlay. A message can be read aloud on a straight, and you answer by voice: hold, speak, look at it, send. Nothing is ever sent before you press send, and chat never goes to the engineer's AI. On your screen it comes and goes with the game, also with *Show in the garage*. The pit wall keeps it before and after a race too, on a phone or as a browser source in OBS.

**Twitch wants to know which app asks.** As long as this version is not registered there, you use an id of your own: the page *Chat* shows the two steps, they cost nothing. Whoever used the race chat of Overlay Manager has one already, and it comes along at the first start; you only sign in once more.

**Your pulse** comes straight from your strap or watch, over the Bluetooth of this PC: no account, no phone, nothing to pair. The overlay is one line, or a box that looks like the one of *Wind* (page *Overlays*, *Heart rate*, *Look*). Switch *Heart rate* on, press *Search*, and click *This is mine* beside the name of your strap. From then on it is found by itself at every start.

- **It is not in the list?** A strap talks to one device at a time. Close Pulsoid, or what else holds it on your phone. Watches and bands send their pulse only when that is switched on: with Amazfit it is "Heart rate push" in the app Zepp. Wear it, on the table it may be silent.
- **The strap must stay with the phone?** *Another way* takes the address of a widget of Pulsoid; its free plan is enough. Whoever used Overlay Manager has one already: it is taken over by itself. It shows your pulse to everybody who has it, so the app keeps it encrypted. If it ever got out, delete that widget at Pulsoid.

## Backup

A new PC, a broken disk, Windows from scratch: the page *Backup* brings back what took you years. It knows the settings of 56 games and tools: iRacing, Le Mans Ultimate, Assetto Corsa and others, wheel bases, pedals, shakers, OBS, Voicemeeter, JoyToKey, and this app itself. You see what it has found on your PC and take out what you do not want: the switch leaves something here for now, the bin takes it off the list, with what was kept of it when you like. That goes into the folder `quarantine` beside your backups for 30 days and is deleted then. Whoever puts the program back on the list before that has it all again. Only its sign-ins lie locked together with those of all others, and leave with the old packages. *Add a folder* and *Add a file* take along whatever else you would miss.

**Where it goes**

- **Into a folder.** The one of Google Drive, OneDrive or Dropbox on your PC is found by itself, and one click takes it: then your backup lies in the cloud too. Another disk or a stick works as well.
- **Straight into Google Drive** (*Google Drive, without its program*). You sign in at Google, and the app sees only the files that it has made there. As long as this version is not registered at Google you need a project of your own; the page shows the five steps, they cost nothing. What you type in there goes along with your keys in the backup, locked with your code, so a new PC needs nothing but that code.

**When.** Once a day when the PC shuts down, in a few seconds: only what has changed is packed. If that was not possible, two minutes after the next start. Never beside a game. The last seven days and one for each month of a year are kept. In a folder of OneDrive or Dropbox it lies at once, and their program sends it on when it can: often only after the next start of the PC.

**Your code.** Keys and files with logins go along too, locked with a code of 25 letters that nobody but you has. *Save the page with the code* writes it down together with everything else that a new PC needs. Print it, or put it on your phone, and do that before anything happens: without the code nobody can open that part, we neither. Whoever does not want his logins there switches *Keep them too, locked* off.

**Without a list and without Google** there are two files, and they are all you need. `settings.json` holds everything that you have set or chosen: overlays and their places, buttons, engineer, scripts, backup, marked drivers. `credentials.json` holds your keys and sign-ins, locked. *Show the files* opens their folder. Copy both to a stick or wherever you like, or press *Save a copy*. On another PC press *Bring them back* and choose the folder, or put both files into the folder yourself while wesimracers is closed. For the keys it asks once for *Your code*, which stands on the same page of the old PC: write it down. Laps, races, recordings and script files that the app keeps itself are not in the two files. The backup above takes those.

**On the new PC** click *I have a backup* at the first start. Choose the folder or sign in, type in your code, and choose what you want back. A folder that you had added yourself asks where it shall go. Nothing of what is there now is lost: *Take it back* brings it back, and keeps what you have changed until then in a folder of its own. What was there before is kept for three months. Buttons that can start something, scripts, add-ons and what your engineer shall always know wait for your yes once more, because somebody could have changed the backup. *Buttons* shows all of its buttons at one place, and one click is enough. The page says at the end where you still have to sign in by yourself, because some logins count on one PC only. Close the games and tools before.

When something looks much smaller than the last time, or has lost its sign-ins, the app keeps the old one and asks you: an empty folder shall not push out a good backup. Until you have answered, that program is not kept any more, and *Home* says so.

## Scripts and links

The page *Scripts* starts what you start by hand today: PowerShell, Python, batch files and programs. Each one by a button or by hand, when Windows starts, when a game starts or ends, or once a day or once a week while nobody plays. *Once a week* means the first day on which you use the PC, from the day on that you choose. Once it has ended well it rests until the next week; after a failure it tries again on the next day, three times at most. They run one after the other, in the order of the list, and the page shows what each one said.

- *Add all scripts of a folder* takes in what you have, at once. Nothing of it runs before you have chosen a moment. The bin takes one off the list, and its file is kept in `scripts-removed`.
- **Pause** beside the bin: it stays on the list with its moment and does not start until you let it go on. Its *Run* button here still works.
- Scripts are copied into the data folder, so they are in your backup. Programs stay where they are, and so does a script that uses files beside it: your backup takes its folder along.
- A script starts only after you have allowed it, and again when its file has changed or a backup has brought something into its folder. No AI can add one or start one.
- One that ends with an error or takes too long says so on *Home*.

**Links between folders.** You keep paints or telemetry on another disk, and a link leads there? The page finds such links in the folders of your games, says when one leads to nowhere, and makes it again on a new PC. No administrator rights are needed. The bin takes a link off this list for good; the link itself and your files stay as they are.

## Where your files are

Everything that the app has written since its install lies in one folder: `settings.json`, `credentials.json`, your races and laps, the summaries of your races, your scripts, what the AI of your engineer reads, debug files and logs. *General*, *Where your files are* names each of them with its folder and a button that opens it. Copy that one folder, and you have a backup made by hand; only the clips have a folder of their own.

**Another folder for all of it:** *Choose a folder*, on a disk that is always in this PC. The app copies everything there while no game runs, and its next start uses the new folder. Nothing is moved or deleted on the way: what lay in the old place stays there in a folder of its own, and the page shows it as *From before the move* until you press *Delete it* yourself. Until that next start you can still say *Leave it where it is*. If the disk with your folder is not there one day, the app waits and asks you instead of beginning anew somewhere else.

## Sharing a PC

Several Windows accounts can share their settings and laps: at the first start, or later under *General*, *Other Windows users of this PC*. You choose with whom. What the app has learned about tracks is shared too. A button can start a program, so share only with people you trust. Your keys (AI services, YouTube, Discord) are shared only if you say so, with a code the others type in once. Sign-ins at ChatGPT, Twitch, YouTube, Pulsoid and Google Drive stay your own, unless both accounts are yours: then switch on *Share your sign-ins too* in each of them, and one sign-in is enough. The other account can then write in your name. After typing in the code, or switching this on, press *Start again now*.

## Change the app by talking to it

Needs a key for an AI (page *Engineer*).

**Settings, at once.** Hold the talk button and say it: "Show five cars ahead in Relative." "Hide the wind." "Talk a bit less." "Speak Portuguese from now on." "Undo that." He sets it and says what it is now. What costs money, sends something away, lets somebody else in or deletes he leaves to you, and names the page.

**What no setting can do.** Say what is wrong or what you would like, to him or on the page *Workshop* (*Home*, *Change this app*): "The gap in Relative should have two decimals." An AI changes the program itself on your PC, builds it, lets it check itself, and starts it when you are out of the car. The page shows what is going on and what it has cost: usually half a dollar to a few dollars, and it asks you after five. If the change needs something the program could not do before, for example the internet, nothing of it runs before you have allowed it.

- *Undo* takes a change back. If the new program does not start or hangs, the old one comes back by itself within a minute, with your settings as they were.
- The first time Microsoft's free build tools are fetched, about 300 MB.
- Your changes stay when the app is updated. The new version first starts as everybody has it. A minute later the app lays your changes over it, builds and checks that, and starts again when you are out of the car. When one does not fit any more the AI makes it again. You hear what came of it, and *Make it again* is there for whatever is missing.
- *Who does the work* is there when Claude Code is on your PC: it can do this instead of an AI with your key, with the account you have signed in with there. It only reads and changes the source. The app builds, checks and starts the program itself. When it is not signed in or used up, one click lets your key go on.
- *Write it yourself*: *Open the source* gives you the source of the program as you have it, with all of your changes in it. Write in it with whatever you like, or copy the order for another AI on this PC. *Build it* does the rest. You can close the app meanwhile, and what you have written is never thrown away.

## When something is wrong

- **No overlay?** *Home* says what is missing. The game must run without a border, and you must sit in the car.
- **Overlays behind the game?** Exclusive full screen. Choose borderless in the game.
- **Stutter?** *After the race* tells what else was busy at that moment. Two overlay programs at the same time are a common cause. While *Debug* is on, the report says what every overlay costs.
- **A gap looks wrong?** Switch on the column *Report a row that looks wrong* in Relative and click the `?` in that row, or give a button the job *Save the last minute for a report*. The moment is kept without names: *Races*, *Open problem reports*.
- **Something else?** *Help and updates*, *Something went wrong?* makes a report without names or keys. Read it, copy it and [write to us](https://github.com/wesimracers/overlay/issues).

**It happens only while you drive, and nobody can say why?** Switch on *Debug* on the page *General* before you go out. From then on every session gets a folder with all of it: what the game handed out, your voice and what was understood of it, every word of the engineer, what he held back and why, what an AI was asked, what the overlays showed, and the log. Begin with `talk.txt` in it. An hour takes about 100 MB, so *Debug* is off at first, the menu and *Home* say so as long as it is on, and when your limit is reached the oldest sessions go. Switch it off, and it asks whether to delete what was saved. The files stay on this PC. They hold your voice and the names of everybody who was there: give them only to somebody you trust.

Your data lies in `%LocalAppData%\wesimracers`. *Remove from this PC* on the page *Help and updates* takes the program away.
