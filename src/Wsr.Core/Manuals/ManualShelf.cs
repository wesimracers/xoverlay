using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Shops;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Manuals;

/// <summary>One version of a manual.</summary>
/// <remarks>With set and not init: only then a field that is missing in the file keeps the value it has here.</remarks>
public sealed record Manual
{
    public string Car { get; set; } = "";
    /// <summary>Its name in the folder.</summary>
    public string File { get; set; } = "";
    /// <summary>Where it was loaded from. Empty = the user has added it.</summary>
    public string Address { get; set; } = "";
    /// <summary>The server's own mark of this version: while it stays the same, nothing is loaded.</summary>
    public string Mark { get; set; } = "";
    public DateTime Added { get; set; }
    /// <summary>Why its text cannot be used, one sentence. Empty when it can.</summary>
    public string Problem { get; set; } = "";
    /// <summary>The numbers that differ from the version before, one line for each setting: "Rear wing angle: range changed from 1-10 to 0-12".</summary>
    public IReadOnlyList<string> Changes { get; set; } = [];
}

/// <summary>
/// The manuals of the cars that are driven: iRacing's own, looked for at most once a week and never while the user drives,
/// and those he has added himself. Every version is kept. They stay on this PC: nothing here sends their text anywhere.
/// </summary>
/// <param name="mayWork">False while the user drives. Asked before a look and again and again while something is loaded.</param>
/// <param name="read">Reads a PDF into a text file, see <see cref="PdfProcess.ReadAsync"/>.</param>
public sealed partial class ManualShelf(string folder, ICarLibrary cars, IWeb web, Func<bool> mayWork, Func<string, string, Task<PdfOutcome>> read, Func<DateTime>? clock = null)
{
    private const int LargestPage = 4 << 20;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7), Day = TimeSpan.FromDays(1);
    private readonly string _listFile = Path.Combine(folder, "manuals.json");
    private readonly Lock _gate = new();
    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);
    private volatile State _state = Load(folder);
    private int _looking;

    /// <summary>What is known, swapped as a whole.</summary>
    internal sealed record State
    {
        public IReadOnlyList<Manual> Manuals { get; set; } = [];
        /// <summary>By name of the car.</summary>
        public Dictionary<string, DateTime> NextLook { get; set; } = [];
        public DateTime NextPage { get; set; }
        /// <summary>The PDFs of iRacing's page: address and caption.</summary>
        public Dictionary<string, string> Page { get; set; } = [];
    }

    [JsonSourceGenerationOptions(WriteIndented = true, RespectNullableAnnotations = true)]
    [JsonSerializable(typeof(State))]
    private sealed partial class StateJson : JsonSerializerContext;

    /// <summary>All versions, the newest last.</summary>
    public IReadOnlyList<Manual> All => _state.Manuals;

    /// <summary>The last job. The next one waits for it, so that a look and an added PDF never meet.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>The user has this car. Call it as often as you like, for example every second: something only happens when a look is due.</summary>
    /// <param name="carPath">As the game writes it, for the car library.</param>
    /// <param name="carName">What the game shows, for cars we do not know yet.</param>
    public void Drives(Sim sim, string carPath, string carName)
    {
        var facts = cars.Find(carPath);
        // var (name, known) = (facts?.Name ?? carName, facts?.ManualUrl ?? "");  // 261226-201731 CLA
        var (name, known) = (NameOf(carPath, carName), facts?.ManualUrl ?? "");  // 261226-201731 CLA
        // Only iRacing publishes manuals. For the cars of others the user can write an address into his own car file.
        if (name.Length == 0 || (sim != Sim.IRacing && known.Length == 0) || !IsDue(_state.NextLook.GetValueOrDefault(name)) || !mayWork()) return;
        if (Interlocked.Exchange(ref _looking, 1) == 0) InTurn(() => LookAsync(name, known, carName));
    }

    /// <summary>The next of his cars that nobody has looked for yet, or not for a week. Call it now and then while no game runs: one car each time, so the server of iRacing has rest in between.</summary>
    /// <param name="folders">As iRacing calls the folders of their setups.</param>
    public void LookFor(IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            var name = NameOf(folder, SetupCars.NameOf(folder));
            // Nobody knows what this one is called, so nothing on the page of iRacing can be found for it.
            if (name == folder || !IsDue(_state.NextLook.GetValueOrDefault(name))) continue;
            Drives(Sim.IRacing, folder, name);
            return;
        }
    }

    /// <summary>What a car is called in the list of manuals.</summary>
    /// <param name="shown">By the game, for a car that nobody of us knows.</param>
    public string NameOf(string carPath, string shown) => cars.Find(carPath)?.Name ?? (SetupCars.NameOf(carPath) is var known && known != carPath ? known : shown);

    /// <summary>Copies a PDF of the user into the folder. Returns what is wrong with it in one sentence, empty when it was added.</summary>
    public async Task<string> AddAsync(string pdf, string car)
    {
        var problem = "";
        await InTurn(async () => problem = await CopyAsync(pdf, car).ConfigureAwait(false)).ConfigureAwait(false);
        return problem;
    }

    /// <summary>The PDF itself.</summary>
    public string PathOf(Manual manual) => Place(manual.File);

    /// <summary>Empty when it has no readable text or its file is gone.</summary>
    public string TextOf(Manual manual)
    {
        try
        {
            return manual.Problem.Length == 0 && File.Exists(TextPlace(manual.File)) ? File.ReadAllText(TextPlace(manual.File)) : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("opening the text of a manual", error);
            return "";
        }
    }

    /// <summary>The text of the newest manual for this car that can be read, empty when there is none. Reads the disk.</summary>
    public string TextFor(string carPath, string carName)
    {
        // var car = cars.Find(carPath)?.Name ?? carName;  // 261226-201731 CLA
        var car = NameOf(carPath, carName);  // 261226-201731 CLA
        return _state.Manuals.Reverse().Where(manual => manual.Car == car).Select(TextOf).FirstOrDefault(text => text.Length > 0) ?? "";
    }

    private Task InTurn(Func<Task> job)
    {
        lock (_gate)
        {
            var before = Work;
            return Work = Task.Run(async () =>
            {
                await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await job().ConfigureAwait(false);
            });
        }
    }

    private async Task<string> CopyAsync(string pdf, string car)
    {
        try
        {
            if (new FileInfo(pdf).Length > PdfLimits.LargestFile) return PdfText.ProblemOf(PdfOutcome.TooHeavy);
            Directory.CreateDirectory(folder);
            var file = Path.GetFileName(pdf);
            // One guide may be good for several cars, and a button is sometimes pressed twice.
            var isHere = File.Exists(Place(file)) && IsSame(Place(file), pdf);
            if (!isHere) File.Copy(pdf, Place(file = Unused(file)));
            var problem = PdfText.ProblemOf(await read(Place(file), TextPlace(file)).ConfigureAwait(false));
            if (problem.Length == 0) Add(new Manual { Car = car, File = file });
            else if (!isHere) File.Delete(Place(file));
            return problem;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("adding a manual", error);
            return "The file could not be copied. Check that it is still there and that the disk is not full.";
        }
    }

    private async Task LookAsync(string car, string known, string gameName)
    {
        var pause = Day;
        try
        {
            if (IsDue(_state.NextPage)) await ReadPageAsync().ConfigureAwait(false);
            var address = ManualPage.For(_state.Page, known, car, gameName);
            // Our facts come from the version we know. When there is a newer one at the first look, both are loaded, and the differences tell what has become wrong.
            if (known.Length > 0 && address != known && NewestOf(car) is null) await FetchAsync(car, known).ConfigureAwait(false);
            if (address.Length > 0) await FetchAsync(car, address).ConfigureAwait(false);
            pause = Week;
        }
        catch (OperationCanceledException) when (!mayWork())
        {
            // The user drives. The next call begins again.
            pause = TimeSpan.Zero;
        }
        catch (Exception error)
        {
            Log.Error("looking for a manual", error);
        }
        Keep(_state with { NextLook = new(_state.NextLook) { [car] = _clock() + pause } });
        Volatile.Write(ref _looking, 0);
    }

    /// <summary>Of those that were loaded.</summary>
    private Manual? NewestOf(string car) => _state.Manuals.LastOrDefault(manual => manual.Car == car && manual.Address.Length > 0);

    private async Task ReadPageAsync()
    {
        using var answer = await GetAsync(ManualPage.Address, "").ConfigureAwait(false);
        var page = answer.Good ? ManualPage.Links(Encoding.UTF8.GetString((await answer.ReadAllAsync(CancellationToken.None, LargestPage).ConfigureAwait(false)).Span)) : [];
        // A page without any manual is not the page. Then the old list goes on.
        if (page.Count > 0) Keep(_state with { Page = page, NextPage = _clock() + Week });
        else
        {
            Log.Warn($"the page with the manuals cannot be used, answer {answer.Status}");
            Keep(_state with { NextPage = _clock() + Day });
        }
    }

    private async Task FetchAsync(string car, string address)
    {
        var last = NewestOf(car);
        var isHere = last is not null && File.Exists(Place(last.File));
        using var answer = await GetAsync(address, isHere && last!.Address == address ? last.Mark : "").ConfigureAwait(false);
        if (answer.Status is 429 or >= 500) throw new WebFault(WebFaultKind.Other, "The server has no time.", answer.Status);
        if (!answer.Good)
        {
            if (answer.Status != 304) Log.Warn($"the manual for {car} cannot be loaded, answer {answer.Status}");
            return;
        }
        Directory.CreateDirectory(folder);
        var fresh = Place("download.part");
        await SaveAsync(answer, fresh).ConfigureAwait(false);
        var manual = new Manual { Car = car, File = NameOf(address), Address = address, Mark = answer.Header("ETag") };
        if (isHere && IsSame(Place(last!.File), fresh))
        {
            File.Delete(fresh);
            Keep(_state with { Manuals = [.. _state.Manuals.Select(old => ReferenceEquals(old, last) ? last with { Address = address, Mark = manual.Mark } : old)] });
            return;
        }
        // The list was lost, but the file is still there.
        if (File.Exists(Place(manual.File)) && IsSame(Place(manual.File), fresh)) File.Delete(fresh);
        else File.Move(fresh, Place((manual = manual with { File = Unused(manual.File) }).File));
        var outcome = await read(Place(manual.File), TextPlace(manual.File)).ConfigureAwait(false);
        Log.Info($"new manual for {car}: {outcome}");
        // Something went wrong, and not because of what is in it: next week it is loaded again.
        if (outcome is PdfOutcome.NotPdf or PdfOutcome.Failed) File.Delete(Place(manual.File));
        else Add(manual with { Problem = PdfText.ProblemOf(outcome), Changes = last is null || outcome != PdfOutcome.Good ? [] : ManualText.Changes(TextOf(last), TextOf(manual)) });
    }

    private Task<WebAnswer> GetAsync(string address, string mark) =>
        web.FollowAsync(mark.Length > 0 ? WebCall.Get(address, new WebHeader("If-None-Match", mark)) : WebCall.Get(address), CancellationToken.None);

    private async Task SaveAsync(WebAnswer answer, string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[65536];
            while (await answer.Body.ReadAsync(buffer).ConfigureAwait(false) is > 0 and var count)
            {
                if (!mayWork()) throw new OperationCanceledException();
                if (file.Length + count > PdfLimits.LargestFile) throw new WebFault(WebFaultKind.TooLarge, "This is no manual, it is far too large.");
                file.Write(buffer, 0, count);
            }
        }
        catch
        {
            // Half a file helps nobody, least of all on a disk that is full.
            File.Delete(path);
            throw;
        }
    }

    /// <summary>The same file for the same car is still one manual, whether it was loaded or added by the user.</summary>
    private void Add(Manual manual) => Keep(_state with { Manuals = [.. _state.Manuals.Where(known => (known.File, known.Car) != (manual.File, manual.Car)), manual with { Added = _clock() }] });

    private void Keep(State state)
    {
        _state = state;
        try
        {
            SafeFile.Write(_listFile, JsonSerializer.SerializeToUtf8Bytes(state, StateJson.Default.State));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It is written again with the next change.
            Log.Error("saving the list of manuals", error);
        }
    }

    private static State Load(string folder) => SafeFile.Read(Path.Combine(folder, "manuals.json"), bytes =>
    {
        var state = JsonSerializer.Deserialize(bytes, StateJson.Default.State)!;
        // The user may delete PDFs in the folder.
        return state with { Manuals = [.. state.Manuals.Where(manual => File.Exists(Path.Combine(folder, manual.File)))] };
    }) ?? new State();

    /// <summary>A date further away than a week comes from a clock that was wrong.</summary>
    private bool IsDue(DateTime next) => next <= _clock() || next > _clock() + Week;

    private string Place(string file) => Path.Combine(folder, file);

    private string TextPlace(string file) => Place(file) + ".txt";

    private static string NameOf(string address)
    {
        var name = string.Concat(Path.GetFileNameWithoutExtension(new Uri(address).AbsolutePath).Where(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' or '.').Take(100));
        return $"{(name.Length > 0 ? name : "manual")}.pdf";
    }

    /// <summary>"Name.pdf", or "Name (2).pdf" when there is one already.</summary>
    private string Unused(string file)
    {
        var (name, free) = (Path.GetFileNameWithoutExtension(file), file);
        for (var i = 2; File.Exists(Place(free)); i++) free = $"{name} ({i}){Path.GetExtension(file)}";
        return free;
    }

    private static bool IsSame(string one, string other) => HashOf(one).AsSpan().SequenceEqual(HashOf(other));

    private static byte[] HashOf(string file)
    {
        using var stream = File.OpenRead(file);
        return SHA256.HashData(stream);
    }
}
