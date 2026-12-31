using System.IO.Compression;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Workshop;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The workshop of a driver with an AI from a script, tools that only pretend, and a program that is exchanged on paper. Every new desk is the next start of the app.</summary>
public abstract class WorkshopEvening : WithFolder
{
    protected const string File1 = "src/Wsr.Core/A.cs", Commit = "0123456789abcdef0123456789abcdef01234567", Update = "fedcba9876543210fedcba9876543210fedcba98";
    private protected readonly ScriptedBrain _brain = new();
    private protected readonly Tools _tools;
    private protected readonly List<string> _taken = [];
    private protected readonly FakeTime _clock = new();
    private protected readonly StandInHands _hands = new();
    private protected bool _drives, _hasAi = true;
    private protected decimal _spent;
    private protected float _limit = 5;
    private protected string _refuses = "";
    private protected Action<Action> _post = static work => work();
    private protected int _calls;

    /// <summary>What the source of the workshop consists of here.</summary>
    protected const string File2 = "src/Wsr.Core/B.cs", File3 = "src/Wsr.Core/C.cs", Lines = "one\ntwo\nthree\nfour\nfive\nsix\n";
    /// <summary>His own Claude Code, when he has chosen it.</summary>
    private protected ICodeProgram? _code;
    private protected bool _wantsCode;

    protected WorkshopEvening()
    {
        _tools = new Tools(Path.Combine(_folder, "source"));
        Pack(_tools.Zip, "rows = 2;\n", "size = 1;\n", Lines);
    }

    private static void Pack(string place, params string[] texts)
    {
        using var zip = ZipFile.Open(place, ZipArchiveMode.Create);
        foreach (var (file, text) in new[] { File1, File2, File3 }.Zip(texts).Append(("docs/ARCHITECTURE.md", "THE CONTRACT")))
            // using (var entry = new StreamWriter(zip.CreateEntry($"xoverlay/{file}").Open())) entry.Write(text);  // 261226-224151 CLA
            using (var entry = new StreamWriter(zip.CreateEntry($"overlay/{file}").Open())) entry.Write(text);  // 261226-224151 CLA
    }

    /// <summary>An update has come: GitHub gives out another source, and the tools are there from the last time.</summary>
    private protected void NewVersion(string a = "rows = 2;\n", string b = "size = 1;\n", string c = Lines)
    {
        Pack(_tools.Zip = Path.Combine(_folder, $"{Guid.NewGuid():N}.zip"), a, b, c);
        _tools.ToFetch = 0;
    }

    private protected WorkshopDesk Desk(int number = 0, string commit = Commit) => new(new WorkshopSurroundings
    {
        Brain = () => new(_hasAi ? _brain : null, "model", ""), Spent = () => _spent, MaySpend = () => true, Limit = () => _limit, Report = static _ => Task.FromResult("[relative] 1 | 2"), Drives = () => _drives,
        Take = program =>
        {
            if (_refuses.Length == 0) _taken.Add(program);
            return _refuses;
        },
        Post = work => _post(work), Hands = _hands, WantsCode = () => _wantsCode || _code is not null, Code = () => _code, Version = commit == Update ? "1.4.0" : "1.3.9",
    }, _tools, _folder, commit, number, _clock);

    private protected string Source => Now(File1);

    private protected string Now(string file) => File.ReadAllText(Path.Combine(_folder, "source", file));

    /// <summary>Somebody writes in the source with tools of his own.</summary>
    private protected void Write(string file, string text)
    {
        var place = Path.Combine(_folder, "source", file);
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        File.WriteAllText(place, text);
    }

    private protected ToolCall Call(string name, string given) => new($"c{++_calls}", name, $"{{{given}}}");

    private protected ToolCall Change(string from, string to, string file = File1) => Call("change", $"\"file\":\"{file}\",\"old\":\"{from}\",\"new\":\"{to}\"");

    private protected void Changes(string from, string to, string words) => _brain.Says(Change(from, to), Call("done", $"\"words\":\"{words}\",\"changed\":true"));

    /// <summary>The app as it is after this order: its program has started.</summary>
    private protected async Task<WorkshopDesk> AfterAsync(WorkshopDesk desk, string from, string to, string words)
    {
        Changes(from, to, words);
        desk.Order(words, withReport: false);
        await desk.Work;
        desk.Check();
        desk.Dispose();
        return Desk(int.Parse(_taken[^1].Split(' ')[1]));
    }

    /// <summary>What an order finds in the source now.</summary>
    private protected async Task<string> SourceForNext(WorkshopDesk desk)
    {
        _brain.Says(Call("done", "\"words\":\"Nothing to do.\",\"changed\":false"));
        desk.Order("Look only", withReport: false);
        await desk.Work;
        return Source;
    }

    /// <summary>Lets time pass until it happens.</summary>
    private protected async Task WaitFor(Func<bool> happens)
    {
        for (var tries = 0; !happens(); tries++)
        {
            Assert.True(tries < 1000);
            _clock.Advance(1);
            await Task.Delay(5);
        }
    }

    private protected sealed class Tools(string folder) : IWorkshopTools
    {
        /// <summary>The version of the running program as GitHub gives it out.</summary>
        public string Zip { get; set; } = folder + ".zip";
        /// <summary>What a build says about the source as it is.</summary>
        public Func<string, string> Compiler { get; set; } = static _ => "";
        public Queue<BenchResult> Makes { get; } = [];
        public Queue<BenchResult> Checks { get; } = [];
        public string Fault { get; set; } = "";
        public Action WhenMade { get; set; } = static () => { };
        public Action WhenChecked { get; set; } = static () => { };
        public int Made { get; private set; }
        public int Checked { get; private set; }
        public int Tested { get; private set; }
        public int Built { get; private set; }
        public int ToFetch { get; set; } = 300;

        public Task<SourceFolder> PrepareAsync(IReadOnlyList<string> changes, bool asItIs, Action<string, float> tells, CancellationToken stop)
        {
            tells("On its way", 0.5f);
            return Fault.Length > 0 ? throw new WorkshopException(Fault) : Task.FromResult(SourceFolder.Lay(folder, Zip, changes, asItIs));
        }

        public Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            Built++;
            var error = Compiler(string.Join('\n', Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(File.ReadAllText)));
            return Task.FromResult(new BenchResult(error.Length == 0, error));
        }

        public Task<BenchResult> TestAsync(string project, string names, CancellationToken stop)
        {
            Tested++;
            return Task.FromResult(new BenchResult(true, ""));
        }

        public Task<BenchResult> MakeAsync(int number, CancellationToken stop)
        {
            Made++;
            WhenMade();
            return Task.FromResult(Makes.TryDequeue(out var result) ? result : new(true, $"program {number}"));
        }

        public Task<BenchResult> CheckAsync(string program, CancellationToken stop)
        {
            Checked++;
            WhenChecked();
            return Task.FromResult(Checks.TryDequeue(out var result) ? result : new(true, ""));
        }
    }
}
