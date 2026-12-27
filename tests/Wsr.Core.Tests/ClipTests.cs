using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Wsr.Core.Clips;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The last seconds in memory, and the film that is made of them.</summary>
public sealed class ClipTests : WithFolder
{
    private const long Second = 10_000_000, Frame = Second / 30;
    private static readonly byte[] Sequence = [0x67, 0x64, 0, 0x33, 0xAC], Setup = [0x68, 0xEE, 0x3C, 0x80];

    /// <summary>As an encoder writes it: every second a picture that stands for itself, with the two descriptions before it.</summary>
    private static ClipPiece Picture(int number, int size = 200, int every = 30)
    {
        var isKey = number % every == 0;
        var data = new List<byte>();
        void Part(byte[] part)
        {
            data.AddRange(data.Count == 0 ? [0, 0, 0, 1] : [0, 0, 1]);
            data.AddRange(part);
        }
        Part([9, 0x10]);
        if (isKey)
        {
            Part(Sequence);
            Part(Setup);
        }
        var body = new byte[size];
        for (var i = 1; i < size; i++) body[i] = (byte)(((number * 7) + i) % 251 + 2);
        body[0] = (byte)(isKey ? 0x65 : 0x41);
        Part(body);
        return new ClipPiece(data.ToArray(), number * Frame, isKey);
    }

    private static ClipPiece Sound(int number) => new(Enumerable.Repeat((byte)number, 100 + (number % 5)).ToArray(), (long)(number * 1024.0 / 48000 * Second), true);

    private static readonly ClipFormat Format = new() { Width = 3440, Height = 1440, OnePicture = Frame, SampleRate = 48000, Channels = 2, SoundSetup = [0x11, 0x90] };

    private static void Add(ClipRing ring, ClipPiece picture) => ring.AddPicture(picture.Data.Span, picture.Time, picture.IsKey);

    [Fact]
    public void Only_the_last_seconds_stay_in_memory_and_they_can_always_be_played()
    {
        var ring = new ClipRing(30, 1_000_000);
        // The recorder starts in the middle of something: nothing can be shown until the first whole picture.
        Add(ring, Picture(1));
        ring.AddSound(Sound(0).Data.Span, 0);
        Assert.Null(ring.Hold());
        Assert.Equal(0, ring.Seconds);
        var sounds = 0;
        for (var i = 30; i < 30 * 100; i++)
        {
            Add(ring, Picture(i));
            // The sound of a moment comes a little after its picture.
            for (; Sound(sounds).Time < (i - 6) * Frame; sounds++) ring.AddSound(Sound(sounds).Data.Span, Sound(sounds).Time);
        }
        Assert.InRange(ring.Seconds, 30, 31.1);
        var (pictures, sound) = ring.Hold()!.Value;
        var first = (int)(pictures[0].Time / Frame);
        Assert.Equal(0, first % 30);
        Assert.Equal(3000 - first, pictures.Count);
        Assert.All(pictures.Select((picture, i) => (picture, Expected: Picture(first + i))), static pair => Assert.True(pair.picture.Data.Span.SequenceEqual(pair.Expected.Data.Span) && pair.picture.IsKey == pair.Expected.IsKey));
        Assert.InRange(sound[0].Time, pictures[0].Time - (Second / 4), pictures[0].Time + (Second / 4));
        Assert.All(sound.Zip(sound.Skip(1)), static pair => Assert.InRange(pair.Second.Time - pair.First.Time, 200_000, 230_000));
    }

    /// <summary>A film of a crash with smoke is larger than one of a straight. And an encoder that never makes a whole picture again must not fill the memory in an evening.</summary>
    [Fact]
    public void Whatever_the_encoder_does_the_memory_has_an_end()
    {
        var ring = new ClipRing(30, 100_000);
        for (var i = 0; i < 3000; i++) Add(ring, Picture(i, size: 2000));
        Assert.InRange(ring.Seconds, 0.5, 2);
        for (var i = 1; i < 3000; i++) Add(ring, Picture(3000 + i, size: 2000, every: int.MaxValue));
        // What builds on a picture that is gone is worth nothing.
        Assert.Null(ring.Hold());
        Add(ring, new ClipPiece(new byte[200_000], 0, true));
        Assert.Null(ring.Hold());
        Add(ring, Picture(6000));
        Assert.Single(ring.Hold()!.Value.Pictures);
    }

    /// <summary>Sizes, whole pictures and saving in any order: what is held stays as it was, byte for byte, and what the ring gives is what went in.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void What_is_saved_is_never_overwritten(int seed)
    {
        var random = new Random(seed);
        var ring = new ClipRing(3, 40_000);
        (IReadOnlyList<ClipPiece> Pictures, IReadOnlyList<ClipPiece> Sound)? held = null;
        var (films, isRight) = (0, true);
        for (var i = 0; i < 20_000; i++)
        {
            var isSound = random.Next(3) == 0;
            // Every byte says to which moment it belongs.
            var data = new byte[random.Next(1, isSound ? 60 : 900)];
            Array.Fill(data, (byte)(i % 251));
            if (isSound) ring.AddSound(data, i * Frame);
            else ring.AddPicture(data, i * Frame, random.Next(12) == 0);
            if (held is null && random.Next(40) == 0) held = ring.Hold();
            if (held is not { } film) continue;
            Assert.Null(ring.Hold());
            isRight &= film.Pictures[0].IsKey && film.Pictures.Concat(film.Sound).All(static piece => piece.Data.Span.IndexOfAnyExcept((byte)(piece.Time / Frame % 251)) < 0);
            if (random.Next(30) != 0) continue;
            (held, films) = (null, films + 1);
            ring.LetGo();
        }
        Assert.True(isRight);
        Assert.InRange(films, 100, 1000);
    }

    /// <summary>Music, then nothing at all, then the engineer: every sound stands where it was, and between them is silence and not a jump.</summary>
    [Fact]
    public void Sound_stands_beside_its_picture()
    {
        const long begin = 7 * Second;
        var mix = new SoundMix(48000, begin);
        var line = new List<short>();
        var piece = new short[2048];
        static short[] Tone(int length, short value) => [.. Enumerable.Repeat(value, length * 2)];
        void TakeUntil(double seconds)
        {
            while (mix.Take(begin + (long)(seconds * Second), piece)) line.AddRange(piece);
        }
        // The moments that Windows tells tremble by some milliseconds.
        for (var i = 0; i < 100; i++) mix.Add(0, begin + (i * Second / 100) + ((i % 3) * 20_000), Tone(480, 1000));
        TakeUntil(3);
        // Two seconds later he speaks, and into the microphone somebody shouts at the same time.
        mix.Add(0, begin + (3 * Second), Tone(4800, 20000));
        mix.Add(1, begin + (3 * Second), Tone(4800, 30000));
        mix.Add(1, begin + (31 * Second / 10), Tone(4800, -5));
        // What comes far too late has no place any more.
        mix.Add(1, begin + Second, Tone(100, 77));
        TakeUntil(4);
        Assert.Equal(4 * 48000 / 1024, line.Count / 2048);
        Assert.Equal(begin + (line.Count / 2 * Second / 48000), mix.Time, 1.0);
        Assert.All(line.Take(48000 * 2), static value => Assert.Equal(1000, value));
        Assert.All(line.Skip(48000 * 2).Take(48000 * 4), static value => Assert.Equal(0, value));
        Assert.All(line.Skip(48000 * 6).Take(9600), static value => Assert.Equal(short.MaxValue, value));
        Assert.All(line.Skip((48000 * 6) + 9600).Take(9600), static value => Assert.Equal(-5, value));
        Assert.All(line.Skip((48000 * 6) + 19200), static value => Assert.Equal(0, value));
    }

    /// <summary>One film for a pile-up, late enough to show what came of it and early enough to show how it began. Nothing about others, nothing old, and nothing when he does not want it.</summary>
    [Fact]
    public void After_an_incident_a_clip_saves_itself()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var (simulator, frame) = (new RaceSimulator(DemoScript.Busy), new Frame());
        var (isOn, saved) = (true, new List<double>());
        var watch = new IncidentWatch(() => isOn, () => saved.Add(race.Now));
        void DriveUntil(double until) => simulator.RunUntil(until, 0.1, frame, frame =>
        {
            race.Update(frame, simulator.Info);
            watch.Follow(race);
        });
        DriveUntil(20);
        Assert.True(race.Session.IsRace);
        race.Events.Add(RaceEventKind.IncidentPoints, race.Me == 0 ? 1 : 0, value: 4);
        DriveUntil(40);
        Assert.Empty(saved);
        var first = race.Now;
        race.Events.Add(RaceEventKind.IncidentPoints, race.Me, value: 1);
        DriveUntil(45);
        Assert.Empty(saved);
        race.Events.Add(RaceEventKind.IncidentPoints, race.Me, value: 4);
        DriveUntil(70);
        Assert.InRange(Assert.Single(saved) - first, 10.8, 11.3);
        // The next one is a new film. And whoever switches it off in the middle gets none.
        race.Events.Add(RaceEventKind.IncidentPoints, race.Me, value: 2);
        DriveUntil(80);
        Assert.InRange(saved[1] - 70, 6.8, 7.4);
        race.Events.Add(RaceEventKind.IncidentPoints, race.Me, value: 2);
        DriveUntil(82);
        isOn = false;
        DriveUntil(100);
        isOn = true;
        DriveUntil(120);
        Assert.Equal(2, saved.Count);
    }

    /// <summary>His words: "the racing game plays in triple monitors, if that is stream or record it is awful, so I must be able to define the area".</summary>
    [Fact]
    public void A_part_of_the_screen_is_a_film_of_its_own_size()
    {
        // Three monitors as one: all of it has to shrink to what an encoder can take, the middle one has not.
        Assert.Equal((4096, 570), default(ClipArea).Film(10320, 1440));
        var middle = ClipArea.MiddleThird(10320, 1440);
        Assert.Equal((new ClipArea(3440, 0, 3440, 1440), (3440, 1440)), (middle, middle.Film(10320, 1440)));
        Assert.Equal(new ClipArea(1920, 0, 1920, 1080), FilmPart.Of(FilmPart.Middle, 0, 0, 0, 0, 5760, 1080));
        // His own part stays on the screen, with even numbers, and one that covers everything is simply everything.
        Assert.Equal(new ClipArea(760, 360, 1920, 1080), FilmPart.Of(FilmPart.Own, 761, 361, 1921, 1081, 3440, 1440));
        Assert.Equal(new ClipArea(3000, 1000, 440, 440), new ClipArea(3000, 1000, 1920, 1080).On(3440, 1440));
        Assert.Equal(new ClipArea(3376, 1376, 64, 64), new ClipArea(9000, 9000, 10, 10).On(3440, 1440));
        Assert.True(new ClipArea(0, 0, 5000, 5000).On(3440, 1440).IsWhole && new ClipArea(5, 5, 0, 100).On(3440, 1440).IsWhole && FilmPart.Of(FilmPart.Whole, 5, 5, 100, 100, 3440, 1440).IsWhole);
        Assert.Equal((1920, 1080), new ClipSettings { Part = FilmPart.Own, PartX = 760, PartY = 360 }.AreaOn(3440, 1440).Film(3440, 1440));
    }

    [Fact]
    public void The_helper_understands_what_it_shall_do()
    {
        var order = new ClipOrder(45, 60, ClipQuality.High, true, true, @"\\.\DISPLAY2");
        Assert.Equal(order, ClipOrder.Parse(order.ToString()));
        Assert.Equal(new ClipOrder(5, 10, ClipQuality.Normal, false, false, ""), ClipOrder.Parse("nonsense"));
        var part = order with { Area = new ClipArea(3440, 0, 3440, 1440) };
        Assert.Equal(part, ClipOrder.Parse(part.ToString()));
        Assert.True(ClipOrder.Parse(order.ToString()).Area.IsWhole);
        // His screen with thirty pictures a second, as OBS has it: about 75 MB for half a minute.
        Assert.InRange(ClipOrder.SizeOf(30, 3440, 1440, 30, ClipQuality.Normal), 70e6, 80e6);
        Assert.InRange(ClipOrder.BitsFor(1920, 1080, 60, ClipQuality.Normal) / 1e6, 11, 14);
        Assert.True(ClipOrder.RoomFor(30, 20_000_000) is > 75_000_000 and < 125_000_000);
        Assert.True(ClipOrder.RoomFor(300, 100_000_000) > 0);
    }

    /// <summary>Box by box, as the standard has it: every picture and every sound is found again where the table of contents says it is.</summary>
    [Fact]
    public void The_film_says_where_everything_is()
    {
        var pictures = Enumerable.Range(0, 95).Select(static i => Picture(i, 100 + (i * 3))).ToList();
        // One picture was late: the one before stands twice as long.
        pictures.RemoveAt(50);
        var sound = Enumerable.Range(0, 150).Select(Sound).ToList();
        using var file = new MemoryStream();
        Mp4File.Write(file, Format, pictures, sound, new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc));
        var bytes = file.ToArray();
        var top = Boxes(bytes, 0, bytes.Length);
        Assert.Equal(["ftyp", "moov", "mdat"], top.Select(static box => box.Name));
        var tracks = Boxes(bytes, top[1].From, top[1].To).Where(static box => box.Name == "trak").ToList();
        Assert.Equal(2, tracks.Count);
        var film = Table(bytes, tracks[0]);
        Assert.Equal(94, film.Count);
        for (var i = 0; i < film.Count; i++)
        {
            // Length in front in place of the mark, and without the parts that stand in the table of contents.
            var body = pictures[i].Data[^(100 + ((i < 50 ? i : i + 1) * 3))..].ToArray();
            Assert.Equal(body.Length, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(film[i].Place)));
            Assert.Equal(body, bytes.AsSpan(film[i].Place + 4, film[i].Size - 4).ToArray());
        }
        var heard = Table(bytes, tracks[1]);
        Assert.Equal(sound.Select(static one => one.Data.Length), heard.Select(static one => one.Size));
        Assert.All(heard.Zip(sound), pair => Assert.Equal(pair.Second.Data.ToArray(), bytes.AsSpan(pair.First.Place, pair.First.Size).ToArray()));
        // 90,000 beats a second: three thousand for each, and once six.
        var lasts = Find(bytes, tracks[0], "stts");
        Assert.Equal([3u, 49, 3000, 1, 6000, 44, 3000], Enumerable.Range(0, 7).Select(i => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(lasts.From + 4 + (i * 4)))));
        var keys = Find(bytes, tracks[0], "stss");
        Assert.Equal([4u, 1, 31, 60, 90], Enumerable.Range(0, 5).Select(i => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(keys.From + 4 + (i * 4)))));

        // Without sound, and without anything.
        using var silent = new MemoryStream();
        Mp4File.Write(silent, Format with { SampleRate = 0 }, pictures, [], DateTime.UtcNow);
        Assert.Single(Boxes(silent.ToArray(), 0, (int)silent.Length)[1] is var moov ? Boxes(silent.ToArray(), moov.From, moov.To).Where(static box => box.Name == "trak") : []);
        Assert.Throws<InvalidDataException>(() => Mp4File.Write(silent, Format, [], [], DateTime.UtcNow));
        Assert.Throws<InvalidDataException>(() => Mp4File.Write(silent, Format, [Picture(1)], [], DateTime.UtcNow));
    }

    /// <summary>He saves a clip onto a disk that has to wake up first, and half a minute later another one: for some seconds nothing could be taken in.</summary>
    [Fact]
    public void After_a_hole_the_sound_goes_on_at_the_right_time()
    {
        using var file = new MemoryStream();
        // Two seconds are missing after the first one.
        var pictures = Enumerable.Range(0, 180).Where(static i => i is < 30 or >= 90).Select(static i => Picture(i)).ToList();
        var sound = Enumerable.Range(0, 280).Where(static i => i is < 47 or >= 141).Select(Sound).ToList();
        Mp4File.Write(file, Format, pictures, sound, DateTime.UtcNow);
        var bytes = file.ToArray();
        var track = Boxes(bytes, 0, bytes.Length).Where(static box => box.Name == "moov").SelectMany(moov => Boxes(bytes, moov.From, moov.To)).Where(static box => box.Name == "trak").ElementAt(1);
        var lasts = Find(bytes, track, "stts");
        // 46 as always, one that lasts until it goes on, and the rest.
        Assert.Equal([3u, 46, 1024, 1, 1024 * 95, 139, 1024], Enumerable.Range(1, 7).Select(i => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(lasts.From + (4 * i)))));
        // Every piece is still where the table says.
        Assert.Equal(sound.Select(static piece => piece.Data.Length), Table(bytes, track).Select(static one => one.Size));
        Assert.All(Table(bytes, track).Zip(sound), one => Assert.Equal(one.Second.Data.Span[0], bytes[one.First.Place]));
        // For the profile "High" the description says all that the standard wants.
        Assert.True(bytes.AsSpan().IndexOf((byte[])[.. Setup, 0xFD, 0xF8, 0xF8, 0]) > 0);
    }

    private static List<(string Name, int From, int To)> Boxes(byte[] bytes, int from, int to)
    {
        List<(string, int, int)> boxes = [];
        for (var at = from; at < to;)
        {
            var size = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));
            Assert.InRange(size, 8, to - at);
            boxes.Add((Encoding.ASCII.GetString(bytes, at + 4, 4), at + 8, at + size));
            at += size;
        }
        return boxes;
    }

    private static (string Name, int From, int To) Find(byte[] bytes, (string Name, int From, int To) track, string name)
    {
        foreach (var step in (string[])["mdia", "minf", "stbl", name]) track = Boxes(bytes, track.From, track.To).First(box => box.Name == step);
        return track;
    }

    /// <summary>Goes through the three tables as a player does.</summary>
    private static List<(int Place, int Size)> Table(byte[] bytes, (string, int, int) track)
    {
        int Number((string Name, int From, int To) box, int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(box.From + (at * 4)));
        var (sizes, places, runs) = (Find(bytes, track, "stsz"), Find(bytes, track, "stco"), Find(bytes, track, "stsc"));
        List<(int, int)> found = [];
        for (var chunk = 1; chunk <= Number(places, 1); chunk++)
        {
            var run = Enumerable.Range(0, Number(runs, 1)).Last(i => Number(runs, 2 + (i * 3)) <= chunk);
            var at = Number(places, 1 + chunk);
            for (var i = 0; i < Number(runs, 3 + (run * 3)); i++)
            {
                found.Add((at, Number(sizes, 3 + found.Count)));
                at += found[^1].Item2;
            }
        }
        Assert.Equal(Number(sizes, 2), found.Count);
        return found;
    }

    /// <summary>With a real film, where the tools for that are there: another program finds no fault in it, in any picture and any sound.</summary>
    [Theory]
    [InlineData(640, 360, 30, true)]
    [InlineData(860, 360, 60, true)]
    [InlineData(320, 240, 30, false)]
    public void Another_program_plays_it(int width, int height, int perSecond, bool withSound)
    {
        if (!File.Exists("/usr/bin/ffmpeg")) return;
        string film = Path.Combine(_folder, "film.h264"), noise = Path.Combine(_folder, "sound.aac"), made = Path.Combine(_folder, "clip.mp4");
        Run("ffmpeg", $"-v error -f lavfi -i testsrc=size={width}x{height}:rate={perSecond}:duration=4 -c:v libx264 -profile:v high -bf 0 -g {perSecond} -x264-params aud=1:repeat-headers=1 -pix_fmt yuv420p -f h264 \"{film}\"");
        Run("ffmpeg", $"-v error -f lavfi -i sine=frequency=440:sample_rate=48000:duration=4 -ac 2 -c:a aac -b:a 160k -f adts \"{noise}\"");
        var one = Second / perSecond;
        var pictures = Pictures(File.ReadAllBytes(film), perSecond);
        var sound = Sounds(File.ReadAllBytes(noise));
        Assert.Equal((4 * perSecond, true), (pictures.Count, sound.Count > 180));
        using (var file = File.Create(made)) Mp4File.Write(file, new ClipFormat { Width = width, Height = height, OnePicture = one + 1, SampleRate = withSound ? 48000 : 0, Channels = 2, SoundSetup = [0x11, 0x90] }, pictures, sound, DateTime.UtcNow);
        Assert.Equal("", Run("ffmpeg", $"-v error -i \"{made}\" -f null -"));
        var said = Run("ffprobe", $"-v error -count_frames -show_entries stream=codec_name,width,height,nb_read_frames,duration,avg_frame_rate,sample_rate,channels -of csv \"{made}\"").Trim().Split('\n');
        Assert.StartsWith(string.Create(CultureInfo.InvariantCulture, $"stream,h264,{width},{height},{perSecond}/1,4.000000,{4 * perSecond}"), said[0], StringComparison.Ordinal);
        if (withSound) Assert.StartsWith("stream,aac,48000,2,", said[1], StringComparison.Ordinal);
        else Assert.Single(said);
    }

    private static string Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        var said = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, said);
        return said;
    }

    /// <summary>A film as one long line of parts, cut before every mark of a new picture.</summary>
    private static List<ClipPiece> Pictures(byte[] film, int perSecond)
    {
        List<int> cuts = [];
        for (var i = 0; i + 4 < film.Length; i++)
            if (film[i] == 0 && film[i + 1] == 0 && film[i + 2] == 0 && film[i + 3] == 1 && (film[i + 4] & 31) == 9) cuts.Add(i);
        cuts.Add(film.Length);
        return [.. Enumerable.Range(0, cuts.Count - 1).Select(i => film[cuts[i]..cuts[i + 1]] is var data ? new ClipPiece(data, i * Second / perSecond, data.AsSpan().IndexOf(new byte[] { 0, 0, 1, 0x65 }) >= 0) : default)];
    }

    private static List<ClipPiece> Sounds(byte[] sound)
    {
        List<ClipPiece> all = [];
        for (var at = 0; at + 7 < sound.Length;)
        {
            var length = ((sound[at + 3] & 3) << 11) | (sound[at + 4] << 3) | (sound[at + 5] >> 5);
            all.Add(new ClipPiece(sound.AsMemory((at + 7)..(at + length)), (long)(all.Count * 1024.0 / 48000 * Second), true));
            at += length;
        }
        return all;
    }
}
