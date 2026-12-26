using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Proof;

/// <param name="Raw">What the ears have written down.</param>
/// <param name="Repaired">What was made of it before anybody else sees it. Empty = it was taken for noise.</param>
/// <param name="Meaning">What the PC understands without an AI. Empty = nothing, so the AI is asked.</param>
/// <param name="Said">What was really said, when somebody has written that down.</param>
internal sealed record HeardFile(string Name, double Sound, string Raw, string Repaired, float Certainty, double Took, string Meaning, string Said, string Fault)
{
    /// <summary>What it may have been instead. Empty = there is no other guess.</summary>
    public string Other { get; init; } = "";
    /// <summary>The file is good, but the ears did not work.</summary>
    public bool IsDeaf { get; init; }
    public (int Words, int Wrong) RawCount { get; init; }
    public (int Words, int Wrong) RepairedCount { get; init; }
}

/// <summary>Lets the ears that are set up on this PC listen to sound files, those that the switch "Debug" has kept, for example, and writes down what they hear and how sure they are.</summary>
public static class HearTrial
{
    /// <summary>Ears that have not worked for so many files in a row hear none of the others either, and each may take them half a minute.</summary>
    private const int MostDeaf = 3;

    /// <param name="folder">With *.wav, one channel and 16 bit. Beside a file may stand a text of the same name with the words that were really said. </param>
    /// <param name="settings">Those of the driver. Only read.</param>
    /// <param name="page">What it is written into, as *.md and as *.json.</param>
    /// <param name="who">What the page calls these ears. Empty = the service and its model.</param>
    /// <returns>False when nobody can listen, there is nothing to listen to, or not one file could be heard.</returns>
    public static async Task<bool> RunAsync(string folder, EngineerSettings settings, Chosen<ISpeechToText> ears, Action<string> tell, CancellationToken stop, string page = "heard", string who = "")
    {
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.wav").Order(StringComparer.Ordinal).ToList() : [];
        if (ears.Part is not { } listener || files.Count == 0)
        {
            tell(files.Count == 0 ? $"There is no sound file (*.wav) in {folder}." : $"Nobody can listen on this PC. {ears.Missing}");
            return false;
        }
        var home = Languages.Parse(settings.Language);
        if (who.Length == 0) who = ears.Model.Length > 0 ? $"{listener.Provider}, {ears.Model}" : listener.Provider;
        List<HeardFile> all = [];
        // The first one also wakes them up, so it is heard twice, and only the second time counts.
        await HearAsync(files[0]).ConfigureAwait(false);
        foreach (var file in files)
        {
            all.Add(await HearAsync(file).ConfigureAwait(false));
            Save(Path.Combine(folder, page), who, all, tell);
            tell($"{all.Count} of {files.Count}: {all[^1].Name} -> {(all[^1].Fault.Length > 0 ? all[^1].Fault : Heard(all[^1]))}");
            if (all.Count < MostDeaf || !all.TakeLast(MostDeaf).All(static one => one.IsDeaf)) continue;
            if (all.Count < files.Count) tell("The other files were not tried.");
            break;
        }
        return all.Exists(one => one.Fault.Length == 0);

        async Task<HeardFile> HearAsync(string file)
        {
            var (name, note) = (Path.GetFileNameWithoutExtension(file), Path.ChangeExtension(file, ".txt"));
            var said = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
            var seconds = 0.0;
            try
            {
                var (pcm, rate) = Wav.Read(File.ReadAllBytes(file));
                seconds = pcm.Length / 2.0 / rate;
                var sound = MemoryMarshal.AsBytes(Resampler.Whole(MemoryMarshal.Cast<byte, short>(pcm.Span), rate, listener.SampleRate).AsSpan()).ToArray();
                await using var session = await listener.OpenAsync(ears.Model, settings.Language, Hearing.RacingWords(home), stop).ConfigureAwait(false);
                // In pieces, as the microphone gives it.
                foreach (var piece in sound.Chunk(listener.SampleRate / 50 * 2)) session.Send(piece);
                var began = Stopwatch.GetTimestamp();
                var repaired = await session.FinishAsync(stop).ConfigureAwait(false);
                var took = Stopwatch.GetElapsedTime(began).TotalSeconds;
                var raw = session.AsHeard.Length > 0 ? session.AsHeard : repaired;
                // He answers in the language he is spoken to in, so that is how it is read.
                var language = SpokenLanguage.Of(repaired, home).FirstOrDefault(home);
                var meant = Hearing.Understand(repaired, language, []);
                return new HeardFile(name, seconds, raw, repaired, session.Certainty, took, meant.Kind == HeardKind.Unsure ? "" : $"{meant.Kind} {meant.Topic}".TrimEnd().ToLowerInvariant(), said, "")
                {
                    Other = session.Other, RawCount = Count(raw), RepairedCount = Count(repaired),
                };

                (int, int) Count(string heard) => said.Length == 0 ? default : WordCount.Of(said, heard, SpokenLanguage.Of(said, home).FirstOrDefault(home));
            }
            catch (Exception error) when (error is AiException or InvalidDataException)
            {
                return new HeardFile(name, seconds, "", "", float.NaN, 0, "", said, error.Message) { IsDeaf = error is AiException };
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new HeardFile(name, seconds, "", "", float.NaN, 0, "", said, "This file cannot be opened. Another program holds it, or it is closed to you.");
            }
        }
    }

    private static void Save(string place, string who, IReadOnlyList<HeardFile> all, Action<string> tell)
    {
        try
        {
            Write(place, who, all);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            tell($"{Path.GetFileName(place)}.md or .json cannot be replaced now, another program may have it open. The newest state is beside it, in a file that ends in .new.");
        }
    }

    /// <summary>What was written down. Ears that have heard nothing at all say so.</summary>
    private static string Heard(HeardFile one) => one.Raw.Length == 0 ? "(nothing)" : one.Other.Length > 0 ? $"{one.Raw} (or: {one.Other})" : one.Raw;

    private static void Write(string place, string who, IReadOnlyList<HeardFile> all)
    {
        SafeFile.Write(place + ".md", Encoding.UTF8.GetBytes(Page(who, all)), keepOld: false);
        SafeFile.Write(place + ".json", AiJson.Write(json =>
        {
            json.WriteStartArray();
            foreach (var one in all)
            {
                json.WriteStartObject();
                json.WriteString("file", one.Name);
                json.WriteNumber("sound_s", Math.Round(one.Sound, 2));
                json.WriteString("heard", one.Raw);
                if (one.Other.Length > 0) json.WriteString("or", one.Other);
                json.WriteString("repaired", one.Repaired);
                if (float.IsNaN(one.Certainty)) json.WriteNull("certainty");
                else json.WriteNumber("certainty", Math.Round(one.Certainty, 3));
                json.WriteNumber("took_s", Math.Round(one.Took, 3));
                json.WriteString("understood_by_the_pc", one.Meaning);
                if (one.Said.Length > 0)
                {
                    json.WriteString("said", one.Said);
                    json.WriteNumber("words", one.RawCount.Words);
                    json.WriteNumber("wrong", one.RawCount.Wrong);
                    json.WriteNumber("wrong_after_repair", one.RepairedCount.Wrong);
                }
                if (one.Fault.Length > 0) json.WriteString("fault", one.Fault);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }).ToArray(), keepOld: false);
    }

    private static string Page(string who, IReadOnlyList<HeardFile> all)
    {
        var page = new StringBuilder($"# What the ears have heard\n\n{DateTime.Now.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture)}, ears: {who}\n\n");
        var (heard, known) = (all.Where(one => one.Fault.Length == 0).ToList(), all.Where(one => one is { Fault.Length: 0, Said.Length: > 0 }).ToList());
        page.Append($"- {all.Count} files, {all.Count - heard.Count} could not be heard, {heard.Count(one => one.Repaired.Length == 0)} were taken for noise, {heard.Count(one => one.Meaning.Length > 0)} the PC understands without an AI\n");
        if (heard.Count > 0) page.Append($"- it took {heard.Select(one => one.Took).Order().ElementAt(heard.Count / 2):0.00} s, the slowest {heard.Max(one => one.Took):0.00} s\n");
        if (known.Sum(one => one.RawCount.Words) is > 0 and var words) page.Append($"- {known.Count} with the true words beside them: {Right(known.Sum(one => one.RawCount.Wrong), words)} of {words} words right, {Right(known.Sum(one => one.RepairedCount.Wrong), words)} after our repair\n");
        page.Append("\n| file | sound | took | certain | written down | after our repair | the PC takes it for | wrong words | really said |\n|---|---|---|---|---|---|---|---|---|\n");
        foreach (var one in all)
        {
            var sure = float.IsNaN(one.Certainty) ? "-" : $"{one.Certainty * 100:0} %";
            page.Append($"| {one.Name} | {one.Sound:0.0} s | {one.Took:0.00} s | {sure} | {Cell(one.Fault.Length > 0 ? one.Fault : Heard(one))} | {(one.Repaired == one.Raw ? "" : one.Repaired.Length == 0 ? "(taken for noise)" : Cell(one.Repaired))} | {one.Meaning} | {(one.Said.Length == 0 ? "" : $"{one.RawCount.Wrong} of {one.RawCount.Words}")} | {Cell(one.Said)} |\n");
        }
        return page.ToString();

        static string Right(int wrong, int words) => $"{100.0 * Math.Max(0, words - wrong) / words:0.0} %";
        static string Cell(string text) => text.Replace("|", "/", StringComparison.Ordinal).ReplaceLineEndings(" ");
    }
}
