using System.Diagnostics;
using Wsr.Core.Net;
using Wsr.Core.Update;
using Wsr.Sign;

// For the one person who releases, on his own PC. How and when: docs/RELEASING.md.
try
{
    switch (args)
    {
        case ["new-key", var spareFolder]: NewKey(spareFolder); return 0;
        case ["sign", var program, .. var otherKey]: Sign(program, otherKey.FirstOrDefault() ?? UsualKey()); return 0;
        case ["look"]: await LookAsync(); return 0;
        case ["ready", var notes]: Ready(notes); return 0;
        default:
            Console.WriteLine("Wsr.Sign new-key <folder on a USB stick>   makes your key, and a spare one on the stick");
            Console.WriteLine("Wsr.Sign sign <wesimracers.exe> [key]      writes update.json and update.json.sig beside it");
            Console.WriteLine("Wsr.Sign look                              shows what the apps out there see now");
            Console.WriteLine("Wsr.Sign ready <file for the notes>        for the build: may this version be released?");
            return 2;
    }
}
catch (ReleaseException problem)
{
    Console.Error.WriteLine(problem.Message);
    return 1;
}

static string UsualKey() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wesimracers release", "update-key.pem");

static Version Own() => typeof(UpdateNews).Assembly.GetName().Version is { } full ? new Version(full.Major, full.Minor, full.Build) : new Version(0, 0, 0);

static string InSource(string file)
{
    for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
        if (File.Exists(Path.Combine(folder.FullName, "wesimracers.slnx"))) return Path.Combine(folder.FullName, file);
    throw new ReleaseException("Start this in the folder with the source code.");
}

static void NewKey(string spareFolder)
{
    var list = InSource("src/Wsr.Core/Update/update-keys.txt");
    if (!Directory.Exists(spareFolder)) throw new ReleaseException($"There is no folder {spareFolder}. Is the stick in?");
    if (File.Exists(UsualKey())) throw new ReleaseException($"You have a key already: {UsualKey()}. A new one is only needed when it is lost.");
    var password = Ask("A password for your key (write it down on paper): ");
    if (password.Length < 10) throw new ReleaseException("Please take at least 10 letters.");
    if (Ask("The same once more: ") != password) throw new ReleaseException("The two are not the same. Nothing was made.");
    var spare = Release.MakeKey(Path.Combine(spareFolder, "wesimracers spare key.pem"), password);
    var usual = Release.MakeKey(UsualKey(), password);
    File.AppendAllText(list, $"{usual}\n{spare}\n");
    Console.WriteLine($"Your key: {UsualKey()}\nThe spare one: {spareFolder}. Take the stick out and keep it somewhere else.\nNow commit src/Wsr.Core/Update/update-keys.txt. It holds only the public halves.");
}

static void Sign(string program, string keyFile)
{
    var info = FileVersionInfo.GetVersionInfo(program);
    var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    var notes = Release.Notes(File.ReadAllText(InSource("docs/CHANGES.md")), version);
    Console.WriteLine($"wesimracers {info.ProductVersion}\n{string.Join('\n', notes.Select(note => $"- {note}"))}");
    using var key = Release.OpenKey(keyFile, Ask("Everybody's app will install this file. Your password signs it: "));
    var news = Release.Sign(program, version, notes, key, UpdateSeal.Known, DateTimeOffset.UtcNow);
    Console.WriteLine($"Signed {news.Version}, {news.Size} bytes, {news.Sha256}.\nPut update.json and update.json.sig beside the program into the release on GitHub, then publish it.");
}

static async Task LookAsync()
{
    var folder = Directory.CreateTempSubdirectory("wsr-sign");
    using var web = new DotNetWeb();
    var updater = new Updater(web, new UpdateSeal(UpdateSeal.Known, UpdateSeal.DotNet), new ProgramFile(Path.Combine(folder.FullName, "none.exe")), UpdateMemory.Load(folder.FullName), new Version(0, 0, 0), new Version(99, 0), TimeProvider.System);
    await updater.LookAsync(default);
    folder.Delete(recursive: true);
    Console.WriteLine($"{updater.State.Text}{(updater.State.News is { } news ? $" Signed {news.Published:d MMMM yyyy}, valid until {news.Expires:d MMMM yyyy}." : "")}");
}

static void Ready(string notesFile)
{
    if (UpdateSeal.Known.Count == 0) throw new ReleaseException("There is no update key yet, so this version could never be updated. Make one first: docs/RELEASING.md.");
    File.WriteAllLines(notesFile, Release.Notes(File.ReadAllText(InSource("docs/CHANGES.md")), Own()).Select(note => $"- {note}"));
    Console.WriteLine(Own());
}

// The letters do not appear on the screen.
static string Ask(string question)
{
    Console.Write(question);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    var typed = "";
    while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        typed = key.Key == ConsoleKey.Backspace ? typed[..Math.Max(0, typed.Length - 1)] : key.KeyChar >= ' ' ? typed + key.KeyChar : typed;
    Console.WriteLine();
    return typed;
}
