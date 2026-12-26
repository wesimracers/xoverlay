# Setups from shops

**What the app does itself.** You click a download at your shop, and wesimracers puts a copy into the right folder of iRacing or Le Mans Ultimate. It never visits a shop and never asks for your login there. VRS, P1Doks and Apex Racing Academy forbid programs that fetch by themselves without their written permission, and most others say nothing clear, so this app comes without one.

**First ask your shop for its own program.** Many say that they have one: VRS One, GO Fast, Coach Dave's Delta and others. It fetches your setups with their permission, and this app leaves the folders of such programs alone.

**Add-ons do the rest.** An add-on is a small program that fetches the files of one shop once a week. You can write one, get one from a friend, or let an AI write it. The app starts it, gives it your login if it needs one, and sorts what it brings like a download. Whether your shop allows that is between you and the shop: without its permission you risk your account there.

> An add-on is not part of wesimracers. It can do everything you can do on this PC. Allow it only if you have read it or trust who wrote it.

## Let an AI write one

Paste this text into any AI and write the name of your shop into its first line. It is also the complete description of how add-ons work. In the app: *Setup*, *Shops*, *Copy the text*.

```text
Write an add-on for the Windows app "wesimracers" that fetches car setups from this shop: <NAME AND WEB ADDRESS OF THE SHOP>

wesimracers puts setups for iRacing and Le Mans Ultimate into the right folders. An add-on only fetches the files. The app sorts them.

BEFORE YOU WRITE ANYTHING
1. Read the terms of use of the shop, or ask me to paste them. If they forbid robots, scripts or automatic downloads, tell me so and stop, unless I have a written permission of the shop. If they say nothing about it, tell me that too, so that I can ask the shop first.
2. If the shop has an official program or an official interface for this, tell me. Use only what the shop has published for such use. Never get around a protection, a limit or a question that shall keep robots out.
3. The add-on works only with my own account, and fetches only what I have paid for or what is free. The files stay exactly as they come and go to nobody else.
4. No name, no password and no key stands in any file. The app hands over my login.
5. It is slow and polite: one request after the other, at least two seconds apart, and only this week's files for my cars.

THE FOLDER
An add-on is a folder with a file "shop.json" and the program itself. shop.json looks like this:
{
  "interface": 1,
  "name": "Name of the shop",
  "address": "https://www.example.com",
  "start": "fetch.ps1",
  "login": true,
  "day": "Tuesday",
  "hour": 9,
  "minutes": 10
}
start: a file in this folder that ends with .ps1 (Windows PowerShell 5.1, which every PC has), .py (Python 3), .js or .mjs (Node), or .exe. Prefer .ps1 without any extra modules.
login: true when the program needs my name and password for the shop.
day, hour: when it is started each week, by the clock of my PC. The race week of iRacing begins on Tuesday at 00:00 UTC. I can change both in the app. If the PC was off, it is started later.
minutes: after this time it is stopped, at most 60.
interface, name, address and start are needed, the rest is not.

WHAT THE PROGRAM GETS
One JSON text through its standard input, which is then closed. Nothing comes with the command line or the environment.
{
  "interface": 1,
  "week": { "from": "2026-12-22", "until": "2026-12-28" },
  "folder": "C:\\...",
  "cars": [ { "folder": "bmwm4gt3", "name": "BMW M4 GT3 EVO" } ],
  "tracks": [ { "code": "MON", "name": "Monza" } ],
  "login": { "name": "...", "password": "..." }
}
week: the race week to fetch for. On a Monday it is already the next one.
folder: an empty folder for the files. The program is also started in it. The app empties it afterwards.
cars: the cars I have setups of, with the folder names of iRacing. tracks: where I have driven lately. Use them to fetch less. Both can be empty.
login: missing when shop.json does not ask for it or when I have not entered it.

WHAT IT GIVES BACK
Files in "folder" that end with .sto, .blap or .olap (iRacing), .svm (Le Mans Ultimate), or .zip with such files inside. One file has at most 4 MB, and all together at most 2,000 files and 120 MB. Everything else is ignored.
The app reads out of the file names which car and track they are for, and asks me when it is not sure. If the program knows more, it also writes "files.json" into the same folder. Only "file" is needed in an entry:
[
  {
    "file": "download1.sto",
    "name": "Name that the shop gives it.sto",
    "car": "bmwm4gt3",
    "track": "MON",
    "kind": "race",
    "wet": false,
    "safe": false,
    "fixed": false,
    "weather": { "airF": 66, "sky": "Partly Cloudy", "humidity": 56, "wind": "S", "windMph": 7 }
  }
]
file: with its sub folder when it has one, "pack/download1.sto". For a .zip, name, car and track count for everything in it. car: iRacing's folder name or the full name. track: a code from the input or the full name. kind: qualifying, race or endurance. safe: easier to drive. weather: the one it was made for. sky: Clear, Mostly Clear, Partly Cloudy, Mostly Cloudy, Cloudy, Overcast, Heavy Overcast or Fog.
Every line that the program prints is shown to me while it runs. Exit code 0 means that all went well, also when there was nothing new. With any other code the last line is shown to me as the reason, so let it be a sentence that helps, such as "The shop did not accept the login."

WHILE IT RUNS
There is no window, and nobody can answer a question. It has low priority and never runs while a game runs: when I start a game, it is stopped at once with everything it has started, and tried again later.
It must not change anything in its own folder. After one changed byte the app asks me again whether I allow it. What it has to remember goes into a folder of its own below %LocalAppData%.
It never prints my login and never writes it into a file.
In Windows PowerShell begin like this. The second line lets every mistake end with a sentence for me and exit code 1:
$ErrorActionPreference = 'Stop'
trap { $_.Exception.Message; exit 1 }
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$job = [Console]::In.ReadToEnd() | ConvertFrom-Json
Give every Invoke-WebRequest the switch -UseBasicParsing. Without it Windows asks a question that nobody can answer.
Write only plain ASCII letters into a .ps1 file, or save it as "UTF-8 with BOM": Windows PowerShell reads an "é" wrongly otherwise. Folders of mine come from $env:USERPROFILE and the like.

WHAT I WANT FROM YOU
All files of the folder, complete, and what you are not sure about. I will try it with: wesimracers.exe --try-shop "C:\path\to\the\folder"
```

## Try it

```powershell
& "$env:LocalAppData\Programs\wesimracers\wesimracers.exe" --try-shop "C:\path\to\the\folder" | Out-Host
```

It starts the add-on once, shows every line it prints, and says for each file where it would go. Nothing is put in place. It gets no login, unless this very folder is an add-on that you have allowed in the app: then yours is used.

`samples/shop-example` in this project is a complete small add-on. It fetches from no shop: it takes files out of a folder that you name.

## Use it

1. *Setup*, *Shops*, *Folder for add-ons*: put the folder of the add-on in there.
2. If you downloaded it: right-click the zip, *Properties*, *Unblock*, before you unpack it. Otherwise Windows holds the program back.
3. The app shows what it is and asks. After you have allowed it, enter your login and press *Fetch now*, or let it come every week.

Your login is encrypted by Windows for your account, and only this add-on gets it. When the folder of an add-on is deleted, the app forgets its login.

## You have scripts already

They stay where they are. Write a `shop.json` and a `fetch.ps1` of a few lines that starts them and copies what they have fetched into the folder it was given:

```powershell
$ErrorActionPreference = 'Stop'
$job = [Console]::In.ReadToEnd() | ConvertFrom-Json
node 'C:\my-scripts\fetch-setups.js'
if ($LASTEXITCODE) { 'My script has failed.'; exit 1 }
Copy-Item 'C:\my-scripts\out\*' $job.folder
```

The app then checks only these two files: what the script itself does is up to you.

## Give it to others

Pack the folder into a zip. Never pack setups, logins or cookies with it: setups are sold for one's own driving only. Say what it does and what the shop's terms say about it.
