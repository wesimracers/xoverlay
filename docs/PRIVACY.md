# Privacy

**wesimracers has no server.** No account, no statistics, no reports by itself. Nothing leaves your PC unless you switch on something that needs it. Two questions go to the internet from the start, and both can be switched off: is there a new version, and is there a manual for your car?

| What | Where it goes | When |
|---|---|---|
| Settings, recordings, what the app learned, notes about drivers | Stays on your PC, in your own folder or the one you share with other Windows users, and in your backup when you have set one up | Always |
| Your backup: settings of your games and tools, and of this app with your races | The folder that you choose. When that is the one of Google Drive, OneDrive or Dropbox, their program sends it on | Only after you have set it up on the page *Backup*: once a day when the PC shuts down, or after the next start |
| The same, when you choose Google Drive directly | Your own Google Drive, folder *wesimracers*. The app asks Google only for the right to the files that it has made itself and cannot see any other. The name of your PC and of your Windows user stands beside them, so that you find the right one | As above. *Sign out* ends it, and what lies there is yours to delete |
| Keys and files with logins in the backup | The same place, locked with a code of 25 letters that stands only on your PC and on the page that you have printed | With every backup, unless you switch *Keep them too, locked* off. Without the code nobody can open them. In folders that you have added yourself, and in those of your tools, the app looks for files that hold a password, by their names and their words, and locks those too. A file over 8 MB is never taken for one |
| Your scripts, and the folders of those that use files beside them | Stay on your PC, and in your backup. What they do is up to whoever wrote them | They run when you have said so, and only after you have allowed each one |
| The film of the last seconds: your screen, what the PC plays, and your microphone when you want that | Stays in the memory of your PC. A clip goes into your folder for videos and nowhere else | Only while you have switched it on and a game has a session, and it is kept only when you press the button |
| Keys and sign-ins | Stay on your PC in `credentials.json`, locked: this PC opens it, another one only with your code. The names of the services can be read in it, never a key. Keys, and sign-ins if you want that too, that you share with other Windows users of this PC lie in the shared folder, locked with the code that they type in | When you enter them |
| Numbers of the race, what your own words for the car mean, and your question | The AI service you chose | Only while the engineer uses it: when you ask, for a call in his own words, for the summary after a session, and for the words in the file of a race, with what the engineer has said during it and the files of earlier races there. Your key, your contract with that company |
| Driver names | The same AI services: the one that thinks, the one that listens, the one whose voice you hear | Only while *Tell him the names of drivers* is on. Off: car numbers |
| Your own names for corners, and your own words for the car | The same AI services: the one that thinks, the one that listens, the one whose voice you hear | When the engineer speaks or thinks about a corner, and with your question |
| What you want your engineer to know in every talk, on the page *Engineer* or in `my-engineer.txt`, and what the AI knows, on the page *AI* or in `ai\AGENTS.md` | The AI service you chose. The files stay with your Windows user, also when you share your data with others on this PC | With every question that the AI answers |
| Your voice | The service that listens for you. With the free ears no service at all: it stays on your PC. Nothing of it is kept, unless *Debug* is on | Only while you hold the talk button, and while you dictate a message for the chat: that button also works with one tap to begin and one to end |
| What the engineer says | The service whose voice you chose. A voice of Windows says it on your PC | When he speaks, and once in advance for the few sentences that cannot wait |
| What you record for your next race here | Stays on your PC, for your Windows user alone. No service hears it | When the engineer asks "Anything for next time?" |
| What *Debug* keeps for finding a fault: what the game hands out, with the names of everybody, your voice and what was understood of it, every word of the engineer, what an AI was asked and answered, the texts on your overlays, the log | Stays on your PC, for your Windows user alone. Never keys, never the chat | Only while you have switched it on, on the page *General*. When you switch it off it asks whether to delete all of it, and *Delete* stays there |
| New files in your Windows folder *Downloads* | Stay on your PC. The app looks for setups and lap files among them and gives your game a copy when you want that. Of the place they came from it keeps the name of the shop, never the address | While the app runs and you are not driving. Every Windows user decides for himself, and it can be switched off: *Setup*, *Shops* |
| Your name and password for a shop | Stay on your PC, encrypted by Windows. The one add-on that you have allowed gets them when it runs, and they are deleted when you no longer allow it | Only when you enter them for an add-on |
| What an add-on does | Up to whoever wrote it. Add-ons are programs of others that you put in yourself; this app comes with none and sends them nothing but the race week, your cars and tracks, and that login | Only after you have allowed it. One changed byte, and you are asked again |
| The setup on your car, your last five sessions on this track, and which overlays are on | The AI service you chose | With every question that the AI answers. Never the values of a bought setup, unless you allow it |
| What your setup tests have shown | The AI service you chose | Only when you talk about setups, and for the summary after practice |
| Lap files of others, with the name in them | Stay on your PC. The name stands only on the page *Overlays*, *Inputs*, and viewers do not see the lap. What it does better than you goes to the AI service you chose | Only when you allow it |
| Chat messages you write | Twitch, YouTube or Discord | Only when you press send. What others write is never given to an AI |
| Marks with lap and place, "Lap 12, P3" | Twitch, for your past broadcast, and OBS on your PC | Only when you switched them on: when you press *Mark this moment*, or by themselves at the start, for places, contacts and the finish |
| Your pulse | Comes from your strap to this PC over Bluetooth and goes nowhere else. Which strap is yours stays on your PC, encrypted by Windows. With a widget of Pulsoid instead it comes from their service, and the address of the widget stays on your PC, encrypted too | Only when you switched it on |
| Is there a new version? | GitHub sees your internet address | Once a day while no game runs. Can be switched off |
| The free ears of the engineer, 500 MB | Fetched from huggingface.co and nuget.org, which see your internet address | Once, after you have clicked *Get his free ears* or *Get his better ears*. *Remove* deletes them |
| Voices of Windows for his other languages, 160 MB | Windows fetches them from Microsoft | Only after you have clicked *Install* |
| Car manuals | Fetched from iRacing's public pages, which see your internet address | About once a week, for the cars you drive and those you have setups of. Can be switched off |
| The settings that a wish of yours is about, and what they are set to | The AI service you chose | Only when you want something in the app to be different. Never a key, and nothing of the settings that only you can change |
| Your wish for the *Workshop*, the source of this app (which is public anyway), and what the overlays show at that moment | The AI service you chose | Only when you order a change. Names of people are left out, and *Send what the overlays show now* switches that part off |
| The same, when you have chosen that Claude Code on your PC does the work, with the names of the settings and the folder in which it works. In the name of that folder stands your Windows account | Anthropic, through your own Claude Code and the account you have signed in with there. This app never sees that sign-in. Claude Code keeps the conversation among its own files, like every other | Only when you order a change, and after an update when one of your changes does not fit any more |
| Microsoft's build tools, 300 MB, and the source of your version | Fetched from Microsoft and GitHub, which see your internet address | Once, before the first change that needs a new program |
| A passage of a manual | The AI service you chose | Only when you ask what the manual says |

**AI services** have rules of their own for what they keep. Google may use what you send with a free key; with a paid key it does not. The others do not train on what is sent with a key. With your ChatGPT plan instead of a key, the settings of your ChatGPT account count.

**Pictures for your stream** never show your chat, your marks and notes about drivers, or what the engineer says.

**The phone and tablet pages** come from your PC over your home network. Whoever has the code can look, nobody can change anything. A new code locks the old one out.

**Problem reports** are texts. You read them before you copy them. They hold no names, no folders, no keys and no chat.

**The diary for finding faults** (`logs` in the data folder) holds no names, keys or chat, and stays small.

**Delete:** single sessions or everything on the page *Race*, *All races*, and what *Debug* has kept of them on the page *General*. The rest is one folder: `%LocalAppData%\wesimracers`. What several Windows users share lies in `%ProgramData%\wesimracers`.
