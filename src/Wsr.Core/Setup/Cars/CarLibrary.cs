using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Setup.Cars;

/// <summary>
/// The cars of iRacing and LMU: our facts, and on top of them those the user has written into a file of his own. Asking is
/// quick and possible from any thread; files are only touched by the constructor, <see cref="ReadOwn"/> and <see cref="LookAgain"/>.
/// </summary>
public sealed class CarLibrary : ICarLibrary
{
    private const int LargestFile = 1 << 20;
    private static readonly JsonDocumentOptions Forgiving = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private readonly string _ownFile;
    private volatile CarReader _cars = null!;
    /// <summary>When the file that was read had been written. Default = it could not be opened.</summary>
    private DateTime _ownFrom;
    private long _nextLook;

    /// <param name="ownFile">"my-cars.json" in the data folder. Empty = only our facts.</param>
    public CarLibrary(string ownFile = "")
    {
        _ownFile = ownFile;
        ReadOwn();
    }

    /// <summary>Every car, for lists and tools. Takes a moment.</summary>
    public IEnumerable<CarFacts> All => _cars.All;

    /// <summary>What could not be used in the user's own file, one plain sentence each. Empty = all is well.</summary>
    public IReadOnlyList<string> Problems => _cars.Problems;

    /// <param name="carPath">
    /// As the game writes it. iRacing's names must fit exactly: a new car is another car. LMU adds words to its names ("Evo")
    /// and cuts long ones, so there the beginning counts.
    /// </param>
    public CarFacts? Find(string carPath) => _cars.Find(carPath);

    /// <summary>For a page beside which he works in his file: reads it again when it has changed since the last time. Call it with every drawing: the disk is asked four times a second at most.</summary>
    public void LookAgain()
    {
        const int pause = 250;
        if (_ownFile.Length == 0 || Environment.TickCount64 < _nextLook) return;
        _nextLook = Environment.TickCount64 + pause;
        if ((SafeFile.WrittenAt(_ownFile) ?? default) != _ownFrom) ReadOwn();
    }

    /// <summary>Reads the user's file again, after he has changed it. A mistake in it never costs one of our facts.</summary>
    public void ReadOwn()
    {
        if (_ownFile.Length > 0) _ownFrom = SafeFile.WrittenAt(_ownFile) ?? default;
        using var stream = typeof(CarLibrary).Assembly.GetManifestResourceStream("cars.json")!;
        var ours = JsonDocument.Parse(stream).RootElement;
        var problem = "";
        try
        {
            _cars = new CarReader(ours, OpenOwn(out problem));
        }
        catch (Exception error)
        {
            Log.Error("understanding the user's car facts", error);
            problem = $"{Path.GetFileName(_ownFile)} cannot be understood, so nothing of it is used.";
            _cars = new CarReader(ours, null);
        }
        if (problem.Length > 0) _cars.Problems.Add(problem);
        if (Problems.Count > 0 && _ownFrom != default) Log.Warn($"own car facts: {Problems.Count} entries cannot be used");
    }

    /// <summary>The user's file, made with an explained example when there is none yet. For a button that opens it in the editor.</summary>
    public string PrepareOwn()
    {
        if (!File.Exists(_ownFile)) SafeFile.Write(_ownFile, Example);
        return _ownFile;
    }

    /// <param name="problem">Why nothing of it can be used, empty when it can or when there is no file.</param>
    private JsonElement? OpenOwn(out string problem)
    {
        problem = "";
        if (_ownFile.Length == 0) return null;
        var name = Path.GetFileName(_ownFile);
        try
        {
            var file = new FileInfo(_ownFile);
            if (!file.Exists) return null;
            if (file.Length > LargestFile) problem = $"{name} is larger than 1 MB, so it is not used.";
            // As text, because some editors put a mark before it or write UTF-16.
            else if (JsonDocument.Parse(File.ReadAllText(_ownFile), Forgiving).RootElement is { ValueKind: JsonValueKind.Object } own) return own;
            else problem = $"{name} must begin with {{ and end with }}, so nothing of it is used.";
        }
        catch (JsonException error)
        {
            problem = $"{name} has a mistake near line {error.LineNumber + 1}, so nothing of it is used. Often a comma or a quotation mark is missing.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("reading the user's car facts", error);
            // His editor may be writing it at this moment. The next look tries again.
            _ownFrom = default;
            problem = $"{name} cannot be opened right now. Close it in other programs, then it is read by itself.";
        }
        return null;
    }

    private static ReadOnlySpan<byte> Example => """
        {
          // Your own facts about cars. What stands here wins over what wesimracers knows.
          // Lines that begin with two strokes are only for reading. Remove the strokes of an example to use it.

          // Correct a car. Write only what is different.
          // "Ferrari 296 GT3": {
          //   "settings": {
          //     "front-bar": { "higher": "less", "step": 1, "min": 1, "max": 6 },
          //     "front-slow-bump": { "note": "Below 3 the nose dives too much for me." }
          //   },
          //   "notes": ["Loses the rear when the tank is nearly empty."]
          // },

          // What a higher number means stands behind "higher": "more" is stiffer, more wing, more help. "less" is the opposite. "unknown" is allowed.
          // Names of settings: rear-wing, front-ride-height, rear-ride-height, front-bar, rear-bar, diff-preload, front-spring, rear-spring,
          // front-slow-bump, front-slow-rebound, rear-slow-bump, rear-slow-rebound, front-camber, front-toe, brake-bias, abs, traction-control ...
          // Two at once: "{}-bar" is front and rear.

          // Add a car that is missing. Behind "paths" comes the name the game uses: the folder of its setups in Documents\iRacing\setups.
          // What all cars of a class have in common comes with "kind": gtp, lmp2, lmp3, gt3, gt4, lmu-hypercar, lmu-gt3 ...
          // "My new GT3": { "kind": "gt3", "paths": ["mynewgt3"], "wheelbase": 2700 }

          // A car of Le Mans Ultimate has (LMU) behind its name: "Ferrari 499P (LMU)".
        }

        """u8;
}
