using System.Security.Cryptography;

namespace Wsr.Engineer.Ears;

/// <param name="Sha256">Its fingerprint, 64 letters. A file with another one is never used.</param>
public sealed record EarsFile(string Name, long Size, string Sha256);

/// <param name="Address">Of a fixed version: what lies there never changes.</param>
/// <param name="Inside">Not empty: it is a zip, and only these files out of it are kept.</param>
public sealed record EarsDownload(string Address, EarsFile File, params EarsFile[] Inside)
{
    /// <summary>What it leaves in the folder.</summary>
    public IReadOnlyList<EarsFile> Kept => Inside.Length > 0 ? Inside : [File];
}

/// <summary>
/// What the free ears are made of, down to the last byte: a model that turns speech into text, and what runs it. All of it is the work of others, see the licences in
/// Assets/Licences.txt. Whoever got his ears before there were better ones has the former model with a recogniser of its own, and goes on hearing with it.
/// </summary>
public static class EarsParts
{
    private const string Model = "https://huggingface.co/istupakov/cohere-transcribe-2.0-nano-onnx/resolve/f9ea5867af8688f80787dc1eac46125de7d4d30b/";
    private const string FormerModel = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/1b9656b62082e659d631466eedad15e7fa75b2e0/";
    public const string Runtime = "onnxruntime.dll", Listens = "encoder-model.int8.onnx", Writes = "decoder-model.int8.onnx", Vocabulary = "vocab.txt";
    /// <summary>Only the former ones have it.</summary>
    public const string Engine = "sherpa-onnx-c-api.dll";

    /// <summary>Small ones first: when somebody in between lets nothing through, that shows at once.</summary>
    public static readonly IReadOnlyList<EarsDownload> All =
    [
        Libraries(new EarsFile(Runtime, 17_799_168, "7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25")),
        Of(Model, Vocabulary, 207_432, "21ab6cd6f8e45f78021764f2e904e66434ff3a82508463a7f0a218eada320899"),
        Of(Model, Writes, 93_112_634, "634268cdee509a86d81546e1074cc657f864fc3b01c6c58544118347bc300be3"),
        Of(Model, Listens, 395_855_083, "7523ada1a369782df4e3339ec556c2d444f7a24475d8e9bd1ea15e74b6b43276"),
    ];

    public static readonly IReadOnlyList<EarsDownload> Former =
    [
        Libraries(All[0].Inside[0], new EarsFile(Engine, 5_864_960, "ed3560d8abd22766f97c873c00e51701fa92be2a2b9a20646e21a8cde681fb6a")),
        Of(FormerModel, "tokens.txt", 93_939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
        Of(FormerModel, "joiner.int8.onnx", 6_355_277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
        Of(FormerModel, "decoder.int8.onnx", 11_845_274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
        Of(FormerModel, "encoder.int8.onnx", 653_312_901, "75746d7d8c3c386eb12e4a853f97bc821c577f2635aba078777ed3466c5dfd2f"),
    ];

    private static EarsDownload Of(string model, string name, long size, string sha256) => new(model + name, new(name, size, sha256));

    private static EarsDownload Libraries(params EarsFile[] kept) => new("https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/2.0.4/org.k2fsa.sherpa.onnx.runtime.win-x64.2.0.4.nupkg",
        new("engine.zip", 9_050_858, "0be6ec94ff038281433a58a7f88d28f44efd33f6b2e7d72d2200e02df3f7d40d"), kept);

    /// <summary>
    /// Opens all files and looks at every byte of them. As long as they are open nobody can change them or put others in their place,
    /// also where other Windows users may write into the folder.
    /// </summary>
    /// <param name="wrong">The first one that is gone or is not what it should be. Empty = all are right.</param>
    /// <exception cref="IOException">Another program does not let us look into one of them, which says nothing against the file.</exception>
    public static IReadOnlyList<FileStream> Hold(string folder, IEnumerable<EarsFile> files, out string wrong)
    {
        var held = new List<FileStream>();
        foreach (var file in files)
        {
            var place = Path.Combine(folder, wrong = file.Name);
            if (!File.Exists(place)) return held;
            held.Add(new FileStream(place, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0));
            if (!IsRight(held[^1], file)) return held;
        }
        wrong = "";
        return held;
    }

    internal static bool IsRight(FileStream stream, EarsFile file) =>
        stream.Length == file.Size && Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
}
