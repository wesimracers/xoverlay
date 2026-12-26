using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.Core.Clips;

/// <summary>What the pieces are, for whoever plays them.</summary>
public sealed record ClipFormat
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>In units of 100 nanoseconds: how long the last picture stands.</summary>
    public required long OnePicture { get; init; }
    /// <summary>Hz, 0 = without sound.</summary>
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    /// <summary>What the encoder of the sound says about itself in two to five bytes.</summary>
    public byte[] SoundSetup { get; init; } = [];
}

/// <summary>
/// Puts pictures (H.264) and sound (AAC) into an ordinary mp4 file that every player opens. Nothing is encoded again, so half a minute is written in a moment. The table of contents stands in front: a browser or a chat can play
/// it while it still arrives.
/// </summary>
public static class Mp4File
{
    /// <summary>Beats of a second for the pictures and for the whole film. 90,000 can be divided by every usual number of pictures.</summary>
    private const int PictureClock = 90_000, FilmClock = 1000;
    private const long Second = 10_000_000;
    private const int SamplesPerPiece = 1024;

    /// <summary>A picture without what stands in the table of contents: the parts of it that go into the file, each with its length in front.</summary>
    private readonly record struct Shot(ReadOnlyMemory<byte> Data, IReadOnlyList<(int From, int To)> Parts, int Size);

    /// <summary>A piece of sound, with when it begins and how long it lasts, in samples.</summary>
    private readonly record struct Tone(ReadOnlyMemory<byte> Data, long Begins, uint Lasts);

    /// <param name="to">Only written, never read and never gone back in.</param>
    /// <param name="sound">What sounds before the first picture is left out.</param>
    /// <exception cref="InvalidDataException">There is no picture, or none that a film can begin with.</exception>
    public static void Write(Stream to, ClipFormat format, IReadOnlyList<ClipPiece> pictures, IReadOnlyList<ClipPiece> sound, DateTime made)
    {
        if (pictures.Count == 0 || !pictures[0].IsKey) throw new InvalidDataException("There is no picture to begin with.");
        var begin = pictures[0].Time;
        var (setup, film) = Split(pictures);
        var heard = format.SampleRate > 0 ? TonesOf([.. sound.Where(piece => piece.Time >= begin)], format.SampleRate) : [];
        int[] sizes = [.. film.Select(static shot => shot.Size)], loud = [.. heard.Select(static tone => tone.Data.Length)];
        var chunks = Interleave(sizes, pictures, heard, format, begin);
        var head = Box("ftyp", box =>
        {
            box.Text("isom");
            box.Number(512);
            foreach (var brand in (string[])["isom", "iso2", "avc1", "mp41"]) box.Text(brand);
        });
        // The places of the chunks are only known when the table of contents has its length, and that does not depend on them.
        var contents = Contents(format, pictures, sizes, setup, heard, chunks, made, 0);
        contents = Contents(format, pictures, sizes, setup, heard, chunks, made, head.Length + contents.Length + 8);
        to.Write(head);
        to.Write(contents);
        var size = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)(8 + sizes.Sum(static one => (long)one) + loud.Sum(static one => (long)one))));
        Encoding.ASCII.GetBytes("mdat", size.AsSpan(4));
        to.Write(size);
        foreach (var chunk in chunks)
            for (var i = chunk.First; i < chunk.First + chunk.Count; i++)
                if (chunk.IsSound) to.Write(heard[i].Data.Span);
                else Write(to, film[i]);
    }

    private static void Write(Stream to, Shot shot)
    {
        Span<byte> length = stackalloc byte[4];
        foreach (var (from, end) in shot.Parts)
        {
            BinaryPrimitives.WriteInt32BigEndian(length, end - from);
            to.Write(length);
            to.Write(shot.Data.Span[from..end]);
        }
    }

    /// <summary>
    /// The pieces follow each other without a gap. But while a film is on its way to a disk that has to wake up first, the next ones may find no room. Then the last one before the hole lasts until it goes on: a file has no
    /// other word for a hole, and without it all that follows would sound too early.
    /// </summary>
    private static List<Tone> TonesOf(IReadOnlyList<ClipPiece> sound, int rate)
    {
        const int hole = SamplesPerPiece * 3 / 2;
        List<Tone> tones = new(sound.Count);
        var at = 0L;
        foreach (var piece in sound)
        {
            var late = ((piece.Time - sound[0].Time) * rate / Second) - at;
            if (late > hole)
            {
                tones[^1] = tones[^1] with { Lasts = tones[^1].Lasts + (uint)late };
                at += late;
            }
            tones.Add(new Tone(piece.Data, at, SamplesPerPiece));
            at += SamplesPerPiece;
        }
        return tones;
    }

    // ---- pictures ----

    /// <summary>An encoder writes one part behind the other with a mark between them. In a file every part has its length in front, and what is the same for all pictures stands once in the table of contents.</summary>
    /// <returns>The two descriptions of the film, and its pictures.</returns>
    private static (IReadOnlyList<byte[]> Setup, IReadOnlyList<Shot> Film) Split(IReadOnlyList<ClipPiece> pictures)
    {
        const int sequence = 7, picture = 8, mark = 9;
        byte[]? first = null, second = null;
        var film = new List<Shot>(pictures.Count);
        foreach (var piece in pictures)
        {
            var data = piece.Data.Span;
            var kept = new List<(int From, int To)>();
            foreach (var (from, to) in PartsOf(data))
                switch (data[from] & 31)
                {
                    case sequence: first ??= data[from..to].ToArray(); break;
                    case picture: second ??= data[from..to].ToArray(); break;
                    case mark: break;
                    default: kept.Add((from, to)); break;
                }
            film.Add(new Shot(piece.Data, kept, kept.Sum(static part => 4 + part.To - part.From)));
        }
        return first is { Length: > 3 } && second is not null ? ([first, second], film) : throw new InvalidDataException("The film does not say how it is made.");
    }

    /// <summary>Where the parts between the marks 0 0 1 begin and end. No part ends with a zero, but some encoders put one more before the mark.</summary>
    private static List<(int From, int To)> PartsOf(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> between = [0, 0, 1];
        List<(int From, int To)> parts = [];
        for (var from = data.IndexOf(between); from >= 0;)
        {
            from += between.Length;
            var next = data[from..].IndexOf(between);
            var to = next < 0 ? data.Length : from + next;
            var end = to;
            while (end > from && data[end - 1] == 0) end--;
            if (end > from) parts.Add((from, end));
            from = next < 0 ? -1 : to;
        }
        return parts;
    }

    // ---- order in the file ----

    /// <summary>Some pictures or some sound that lie side by side.</summary>
    private readonly record struct Chunk(bool IsSound, int First, int Count, long Bytes);

    /// <summary>Half a second of film, then its sound: a player never has to jump far.</summary>
    private static List<Chunk> Interleave(int[] film, IReadOnlyList<ClipPiece> pictures, IReadOnlyList<Tone> heard, ClipFormat format, long begin)
    {
        List<Chunk> chunks = [];
        var (picture, sound) = (0, 0);
        for (var until = begin + (Second / 2); picture < film.Length || sound < heard.Count; until += Second / 2)
        {
            var isLast = picture >= film.Length;
            var from = picture;
            while (picture < film.Length && pictures[picture].Time < until) picture++;
            if (picture > from) chunks.Add(new Chunk(false, from, picture - from, SizeOf(film.AsSpan(from..picture))));
            from = sound;
            while (sound < heard.Count && (isLast || (double)heard[sound].Begins / format.SampleRate < (double)(until - begin) / Second)) sound++;
            if (sound > from) chunks.Add(new Chunk(true, from, sound - from, heard.Skip(from).Take(sound - from).Sum(static tone => (long)tone.Data.Length)));
        }
        return chunks;

        static long SizeOf(ReadOnlySpan<int> pieces)
        {
            var all = 0L;
            foreach (var one in pieces) all += one;
            return all;
        }
    }

    // ---- table of contents ----

    private static byte[] Contents(ClipFormat format, IReadOnlyList<ClipPiece> pictures, int[] film, IReadOnlyList<byte[]> setup, IReadOnlyList<Tone> heard, List<Chunk> chunks, DateTime made, long at)
    {
        var since1904 = (uint)Math.Clamp((made.ToUniversalTime() - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds, 0, uint.MaxValue);
        var begin = pictures[0].Time;
        var times = pictures.Select(picture => Beat(picture.Time - begin)).Append(Beat(pictures[^1].Time + format.OnePicture - begin)).ToArray();
        var lasts = times.Skip(1).Zip(times, static (next, now) => (uint)Math.Max(1, next - now)).ToArray();
        var (filmLasts, soundLasts) = (lasts.Sum(static one => (long)one), heard.Sum(static tone => (long)tone.Lasts));
        var places = new long[chunks.Count];
        for (var i = 0; i < places.Length; i++) places[i] = i == 0 ? at : places[i - 1] + chunks[i - 1].Bytes;
        var longest = Math.Max(filmLasts * FilmClock / PictureClock, format.SampleRate > 0 ? soundLasts * FilmClock / format.SampleRate : 0);

        return Box("moov", moov =>
        {
            moov.Full("mvhd", 0, 0, box =>
            {
                box.Number(since1904);
                box.Number(since1904);
                box.Number(FilmClock);
                box.Number((uint)longest);
                box.Number(0x10000);
                box.Short(0x100);
                box.Zeros(10);
                box.Upright();
                box.Zeros(24);
                box.Number(3);
            });
            moov.Inside("trak", trak =>
            {
                trak.Full("tkhd", 0, 3, box => Track(box, 1, filmLasts * FilmClock / PictureClock, 0, format.Width, format.Height));
                trak.Inside("mdia", mdia =>
                {
                    mdia.Full("mdhd", 0, 0, box => Media(box, PictureClock, filmLasts));
                    mdia.Full("hdlr", 0, 0, static box => Kind(box, "vide", "Pictures"));
                    mdia.Inside("minf", minf =>
                    {
                        minf.Full("vmhd", 0, 1, static box => box.Zeros(8));
                        minf.Inside("dinf", Here);
                        minf.Inside("stbl", stbl =>
                        {
                            stbl.Full("stsd", 0, 0, box =>
                            {
                                box.Number(1);
                                box.Inside("avc1", avc1 => Film(avc1, format, setup));
                            });
                            Lasts(stbl, lasts);
                            stbl.Full("stss", 0, 0, box =>
                            {
                                var keys = Enumerable.Range(0, pictures.Count).Where(i => pictures[i].IsKey).ToArray();
                                box.Number((uint)keys.Length);
                                foreach (var key in keys) box.Number((uint)key + 1);
                            });
                            Where(stbl, film, chunks, places, isSound: false);
                        });
                    });
                });
            });
            if (heard.Count == 0) return;
            int[] loud = [.. heard.Select(static tone => tone.Data.Length)];
            moov.Inside("trak", trak =>
            {
                trak.Full("tkhd", 0, 3, box => Track(box, 2, soundLasts * FilmClock / format.SampleRate, 0x100, 0, 0));
                trak.Inside("mdia", mdia =>
                {
                    mdia.Full("mdhd", 0, 0, box => Media(box, (uint)format.SampleRate, soundLasts));
                    mdia.Full("hdlr", 0, 0, static box => Kind(box, "soun", "Sound"));
                    mdia.Inside("minf", minf =>
                    {
                        minf.Full("smhd", 0, 0, static box => box.Zeros(4));
                        minf.Inside("dinf", Here);
                        minf.Inside("stbl", stbl =>
                        {
                            stbl.Full("stsd", 0, 0, box =>
                            {
                                box.Number(1);
                                box.Inside("mp4a", mp4a => Sound(mp4a, format, loud));
                            });
                            Lasts(stbl, [.. heard.Select(static tone => tone.Lasts)]);
                            Where(stbl, loud, chunks, places, isSound: true);
                        });
                    });
                });
            });
        });

        static long Beat(long time) => (long)Math.Round((double)time * PictureClock / Second);
    }

    private static void Track(BoxWriter box, uint number, long lasts, ushort volume, int width, int height)
    {
        box.Zeros(8);
        box.Number(number);
        box.Zeros(4);
        box.Number((uint)lasts);
        box.Zeros(12);
        box.Short(volume);
        box.Zeros(2);
        box.Upright();
        box.Number((uint)width << 16);
        box.Number((uint)height << 16);
    }

    private static void Media(BoxWriter box, uint clock, long lasts)
    {
        const ushort noLanguage = 0x55C4;
        box.Zeros(8);
        box.Number(clock);
        box.Number((uint)lasts);
        box.Short(noLanguage);
        box.Zeros(2);
    }

    private static void Kind(BoxWriter box, string kind, string name)
    {
        box.Zeros(4);
        box.Text(kind);
        box.Zeros(12);
        box.Text(name);
        box.Zeros(1);
    }

    /// <summary>All of it lies in this file.</summary>
    private static void Here(BoxWriter dinf) => dinf.Full("dref", 0, 0, static box =>
    {
        box.Number(1);
        box.Full("url ", 0, 1, static _ => { });
    });

    private static void Film(BoxWriter box, ClipFormat format, IReadOnlyList<byte[]> setup)
    {
        var (sequence, picture) = (setup[0], setup[1]);
        box.Zeros(6);
        box.Short(1);
        box.Zeros(16);
        box.Short((ushort)format.Width);
        box.Short((ushort)format.Height);
        box.Number(0x480000);
        box.Number(0x480000);
        box.Zeros(4);
        box.Short(1);
        box.Zeros(32);
        box.Short(24);
        box.Short(0xFFFF);
        box.Inside("avcC", avcC =>
        {
            avcC.Bytes([1, sequence[1], sequence[2], sequence[3], 0xFF, 0xE1]);
            avcC.Short((ushort)sequence.Length);
            avcC.Bytes(sequence);
            avcC.Bytes([1]);
            avcC.Short((ushort)picture.Length);
            avcC.Bytes(picture);
            // The higher profiles say once more which colours and how many bits there are: those of television, eight each, and nothing else.
            if (sequence[1] is 100 or 110 or 122 or 144) avcC.Bytes([0xFD, 0xF8, 0xF8, 0]);
        });
        // The colours of television, as the graphics card has made them out of those of the screen.
        box.Inside("colr", static colr =>
        {
            colr.Text("nclx");
            colr.Short(1);
            colr.Short(1);
            colr.Short(1);
            colr.Zeros(1);
        });
        box.Inside("pasp", static pasp =>
        {
            pasp.Number(1);
            pasp.Number(1);
        });
    }

    private static void Sound(BoxWriter box, ClipFormat format, int[] heard)
    {
        box.Zeros(6);
        box.Short(1);
        box.Zeros(8);
        box.Short((ushort)format.Channels);
        box.Short(16);
        box.Zeros(4);
        box.Number((uint)format.SampleRate << 16);
        var perSecond = (uint)(heard.Sum(static one => (long)one) * 8 * format.SampleRate / Math.Max(1, (long)heard.Length * SamplesPerPiece));
        box.Full("esds", 0, 0, esds =>
        {
            // Descriptions in one another, each with its number and its length.
            var setup = format.SoundSetup;
            esds.Bytes([3, (byte)(3 + 2 + 13 + 2 + setup.Length + 3)]);
            esds.Short(2);
            esds.Bytes([0, 4, (byte)(13 + 2 + setup.Length), 0x40, 0x15, 0, 0x18, 0]);
            esds.Number(perSecond);
            esds.Number(perSecond);
            esds.Bytes([5, (byte)setup.Length]);
            esds.Bytes(setup);
            esds.Bytes([6, 1, 2]);
        });
    }

    /// <summary>How long every piece lasts, those that last the same together.</summary>
    private static void Lasts(BoxWriter stbl, IReadOnlyList<uint> lasts) => stbl.Full("stts", 0, 0, box =>
    {
        List<(uint Count, uint Lasts)> runs = [];
        foreach (var one in lasts)
            if (runs.Count > 0 && runs[^1].Lasts == one) runs[^1] = (runs[^1].Count + 1, one);
            else runs.Add((1, one));
        box.Number((uint)runs.Count);
        foreach (var (count, one) in runs)
        {
            box.Number(count);
            box.Number(one);
        }
    });

    /// <summary>In which chunk every piece lies, how large it is, and where the chunks are.</summary>
    private static void Where(BoxWriter stbl, int[] pieces, List<Chunk> chunks, long[] places, bool isSound)
    {
        var ours = chunks.Select((chunk, i) => (chunk, Place: places[i])).Where(one => one.chunk.IsSound == isSound).ToList();
        stbl.Full("stsc", 0, 0, box =>
        {
            List<(int First, int Count)> runs = [];
            for (var i = 0; i < ours.Count; i++)
                if (runs.Count == 0 || runs[^1].Count != ours[i].chunk.Count) runs.Add((i + 1, ours[i].chunk.Count));
            box.Number((uint)runs.Count);
            foreach (var (first, count) in runs)
            {
                box.Number((uint)first);
                box.Number((uint)count);
                box.Number(1);
            }
        });
        stbl.Full("stsz", 0, 0, box =>
        {
            box.Number(0);
            box.Number((uint)pieces.Length);
            foreach (var piece in pieces) box.Number((uint)piece);
        });
        stbl.Full("stco", 0, 0, box =>
        {
            box.Number((uint)ours.Count);
            foreach (var (_, place) in ours) box.Number(checked((uint)place));
        });
    }

    private static byte[] Box(string name, Action<BoxWriter> write)
    {
        var writer = new BoxWriter();
        writer.Inside(name, write);
        return writer.ToArray();
    }

    /// <summary>A file of this kind is made of boxes in boxes: length, name of four letters, content. All numbers have their large end first.</summary>
    private sealed class BoxWriter
    {
        private readonly List<byte> _all = [];

        public byte[] ToArray() => [.. _all];

        public void Number(uint value)
        {
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(four, value);
            _all.AddRange(four);
        }

        public void Short(ushort value)
        {
            Span<byte> two = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(two, value);
            _all.AddRange(two);
        }

        public void Bytes(ReadOnlySpan<byte> bytes) => _all.AddRange(bytes);

        public void Zeros(int count) => _all.AddRange(new byte[count]);

        public void Text(string text) => _all.AddRange(Encoding.ASCII.GetBytes(text));

        /// <summary>Neither turned nor stretched.</summary>
        public void Upright()
        {
            foreach (var part in (uint[])[0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000]) Number(part);
        }

        public void Inside(string name, Action<BoxWriter> write)
        {
            var from = _all.Count;
            Number(0);
            Text(name);
            write(this);
            BinaryPrimitives.WriteInt32BigEndian(CollectionsMarshal.AsSpan(_all)[from..], _all.Count - from);
        }

        public void Full(string name, byte version, uint flags, Action<BoxWriter> write) => Inside(name, box =>
        {
            box.Number(((uint)version << 24) | flags);
            write(box);
        });
    }
}
