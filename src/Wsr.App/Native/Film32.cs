using System.Buffers;
using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>What Windows has for pictures of the screen and for making a film of them. The numbers of the methods and all identifiers are those of its headers.</summary>
internal static unsafe partial class Film32
{
    // ---- the graphics card ----

    public const int NothingNew = unchecked((int)0x887A0027), ScreenLost = unchecked((int)0x887A0026), NotForFilms = unchecked((int)0x887A0004);
    public static readonly Guid Factory = new("770AAE78-F26F-4DBA-A829-253C83D1B387"), GraphicsDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C"), Output1 = new("00CDDEA8-939B-4B83-A340-A685226666CC"),
        Texture = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C"), FilmDevice = new("10EC4D5B-975A-4689-B9E4-D0AAC30FE333"), FilmContext = new("61F21C45-3C0E-4A74-9CEA-67100D9AD5E4"), ManyThreads = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");

    [LibraryImport("dxgi")]
    public static partial int CreateDXGIFactory1(in Guid face, out nint factory);

    [LibraryImport("d3d11")]
    public static partial int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint version, out nint device, out int level, out nint context);

    [StructLayout(LayoutKind.Sequential)]
    public struct AdapterNote { public fixed char Name[128]; public uint Vendor, Device, System, Revision; public nuint Memory, More, Shared; public long Id; }

    [StructLayout(LayoutKind.Sequential)]
    public struct OutputNote { public fixed char Name[32]; public Rect32 Place; public int IsUsed, Turned; public nint Monitor; }

    [StructLayout(LayoutKind.Sequential)]
    public struct CopyNote { public uint Width, Height, RateUp, RateDown, Format, Lines, Scaling, Turned; public int IsInMemory; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PictureNote { public long Shown, MouseMoved; public uint Count; public int Joined, Hidden, MouseX, MouseY, MouseSeen; public uint Notes, Shape; }

    [StructLayout(LayoutKind.Sequential)]
    public struct TextureNote { public uint Width, Height, Steps, Layers, Format, Samples, Quality, Usage, Uses, Processor, More; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FilmNote { public uint Lines, InUp, InDown, InWidth, InHeight, OutUp, OutDown, OutWidth, OutHeight, Usage; }

    /// <summary>One picture that goes into the machine for colours.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FilmStream { public int On; public uint Output, Field, Past, Future; public nint PastOnes, Now, FutureOnes, PastRight, Right, FutureRight; }

    // ---- the film ----

    public const int NoEventYet = unchecked((int)0xC00D3E80), WantsMore = unchecked((int)0xC00D6D72), HasChanged = unchecked((int)0xC00D6D61);
    public static readonly Guid Transform = new("BF94C121-5B05-4E6F-8000-BA598961414D"), Events = new("2CD0BD52-BCD5-4B89-B62C-EADC0C031E7D"), Settings = new("901DB4C7-31CE-41A2-85DC-8FA0BF41B8DA"),
        FilmEncoders = new("F79EAC7D-E545-4387-BDEE-D647D7BDE42A"), SoundEncoder = new("93AF0C51-2275-45D2-A35B-F2BA21CAED00"),
        Video = new("73646976-0000-0010-8000-00AA00389B71"), Audio = new("73647561-0000-0010-8000-00AA00389B71"),
        H264 = new("34363248-0000-0010-8000-00AA00389B71"), Nv12 = new("3231564E-0000-0010-8000-00AA00389B71"), Pcm = new("00000001-0000-0010-8000-00AA00389B71"), Aac = new("00001610-0000-0010-8000-00AA00389B71"),
        MajorType = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F"), SubType = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5"), BitRate = new("20332624-FB0D-4D9E-BD0D-CBF6786C102E"), FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D"),
        FrameRate = new("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0"), PixelShape = new("C6376A1E-8D0A-4027-BE45-6D9A0AD39BB6"), Interlace = new("E2724BB8-E676-4806-B4B2-A8D6EFB44CCD"), Profile = new("AD76A80B-2D5C-4E0B-B375-64E520137036"),
        Range = new("C21B8EE5-B956-4071-8DAF-325EDF5CAB11"), Matrix = new("3E23D450-2C75-4D25-A00E-B91670D12327"), Curve = new("5FB0FCE9-BE5C-4935-A811-EC838F8EED93"), Primaries = new("DBFBE4D7-0740-4EE0-8192-850AB0E21935"),
        Channels = new("37E48BF5-645E-4C5B-89DE-ADA9E29B696A"), Rate = new("5FAEEAE7-0290-4C31-9E8A-C534F68D9DBA"), Bits = new("F2DEB57F-40FA-4764-AA33-ED4F2D1FF669"), BytesPerSecond = new("1AAB75C8-CFEF-451C-AB95-AC034B8E1731"),
        BytesPerStep = new("322DE230-9EEB-43BD-AB7A-FF412251541D"), UserData = new("B6BC765F-4C3B-40A4-BD51-2535B66FE09D"), AacKind = new("BFBABE79-7434-4D1C-94F0-72A3B9E17188"), SequenceHeader = new("3C036DE7-3AD0-4C9E-9216-EE6D6AC21CB3"),
        IsAsync = new("F81A699A-649A-497D-8C73-29F8FED6AD7A"), UnlockAsync = new("E5666D6B-3422-4EB6-A421-DA7DB1F8E207"), IsKey = new("9CDF01D8-A0F0-43BA-B077-EAA06CBD728A"),
        MakerOfEncoder = new("3AECB0CC-035B-4BCC-8185-2B8D551EF3AF"), NameOfEncoder = new("314FFBAE-5B41-4C95-9C19-4E7D586FACE3"),
        RateControl = new("1C0608E9-370C-4710-8A58-CB6181C42423"), MeanRate = new("F7222374-2144-4815-B550-A37F8E12EE52"), PeakRate = new("9651EAE4-39B9-4EBF-85EF-D7F444EC7465"), KeyEvery = new("95F31B26-95A4-41AA-9303-246A7FC6EEF1"),
        PicturesBetween = new("8D390AAC-DC5C-4200-B57F-814D04BABAB2");

    [LibraryImport("mfplat")]
    public static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat")]
    public static partial int MFShutdown();

    [LibraryImport("mfplat")]
    public static partial int MFCreateMediaType(out nint type);

    [LibraryImport("mfplat")]
    public static partial int MFCreateSample(out nint sample);

    [LibraryImport("mfplat")]
    public static partial int MFCreateMemoryBuffer(uint size, out nint buffer);

    [LibraryImport("mfplat")]
    public static partial int MFCreateDXGIDeviceManager(out uint token, out nint manager);

    [LibraryImport("mfplat")]
    public static partial int MFCreateDXGISurfaceBuffer(in Guid face, nint surface, uint part, int bottomUp, out nint buffer);

    [LibraryImport("mfplat")]
    public static partial int MFTEnumEx(Guid category, uint flags, in FilmKind input, in FilmKind output, out nint* found, out uint count);

    [LibraryImport("ole32")]
    public static partial void CoTaskMemFree(nint memory);

    [StructLayout(LayoutKind.Sequential)]
    public struct FilmKind { public Guid Major, Sub; }

    [StructLayout(LayoutKind.Sequential)]
    public struct OutputInfo { public uint Flags, Size, Alignment; }

    [StructLayout(LayoutKind.Sequential)]
    public struct OutputPiece { public uint Stream; public nint Sample; public uint State; public nint Events; }

    /// <summary>A number for a setting of an encoder, as old Basic wrote it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SettingValue { public ushort Kind, A, B, C; public ulong Value; public nint More; }

    // ---- notes at a thing of Media Foundation ----

    public static void Set(nint notes, in Guid key, uint value)
    {
        fixed (Guid* id = &key) Com.Check(((delegate* unmanaged<nint, Guid*, uint, int>)Com.Method(notes, 21))(notes, id, value));
    }

    /// <summary>Two numbers side by side: width and height, or so many in so many seconds.</summary>
    public static void Set(nint notes, in Guid key, uint first, uint second)
    {
        fixed (Guid* id = &key) Com.Check(((delegate* unmanaged<nint, Guid*, ulong, int>)Com.Method(notes, 22))(notes, id, ((ulong)first << 32) | second));
    }

    public static void Set(nint notes, in Guid key, in Guid value)
    {
        fixed (Guid* id = &key, what = &value) Com.Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Com.Method(notes, 24))(notes, id, what));
    }

    /// <summary>0 when it is not there.</summary>
    public static uint Number(nint notes, in Guid key)
    {
        uint value = 0;
        fixed (Guid* id = &key) return ((delegate* unmanaged<nint, Guid*, uint*, int>)Com.Method(notes, 7))(notes, id, &value) < 0 ? 0 : value;
    }

    /// <summary>Empty when it is not there.</summary>
    public static string Text(nint notes, in Guid key)
    {
        char* text;
        uint length;
        fixed (Guid* id = &key) return ((delegate* unmanaged<nint, Guid*, char**, uint*, int>)Com.Method(notes, 13))(notes, id, &text, &length) < 0 ? "" : Com.TakeText(text);
    }

    /// <summary>Empty when it is not there.</summary>
    public static byte[] Bytes(nint notes, in Guid key)
    {
        uint size;
        fixed (Guid* id = &key)
        {
            if (((delegate* unmanaged<nint, Guid*, uint*, int>)Com.Method(notes, 14))(notes, id, &size) < 0 || size == 0) return [];
            var bytes = new byte[size];
            fixed (byte* to = bytes) Com.Check(((delegate* unmanaged<nint, Guid*, byte*, uint, uint*, int>)Com.Method(notes, 15))(notes, id, to, size, &size));
            return bytes;
        }
    }

    // ---- pieces of a film ----

    /// <summary>A piece with its place in time, in units of 100 nanoseconds. It keeps the buffer.</summary>
    public static nint Sample(nint buffer, long time, long lasts)
    {
        Com.Check(MFCreateSample(out var sample));
        Com.Check(((delegate* unmanaged<nint, nint, int>)Com.Method(sample, 42))(sample, buffer));
        Com.Check(((delegate* unmanaged<nint, long, int>)Com.Method(sample, 36))(sample, time));
        Com.Check(((delegate* unmanaged<nint, long, int>)Com.Method(sample, 38))(sample, lasts));
        return sample;
    }

    public static long TimeOf(nint sample)
    {
        long time = 0;
        return ((delegate* unmanaged<nint, long*, int>)Com.Method(sample, 35))(sample, &time) < 0 ? 0 : time;
    }

    /// <summary>Lets somebody read what is in it. He may not keep it.</summary>
    public static void Read(nint sample, ReadOnlySpanAction<byte, nint> reader)
    {
        nint buffer;
        Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(sample, 41))(sample, &buffer));
        try
        {
            byte* data;
            uint length;
            Com.Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Com.Method(buffer, 3))(buffer, &data, null, &length));
            try
            {
                reader(new ReadOnlySpan<byte>(data, (int)length), sample);
            }
            finally
            {
                ((delegate* unmanaged<nint, int>)Com.Method(buffer, 4))(buffer);
            }
        }
        finally
        {
            Com.Release(ref buffer);
        }
    }

    /// <summary>A buffer of Windows with this in it.</summary>
    public static nint Buffer(ReadOnlySpan<byte> content)
    {
        Com.Check(MFCreateMemoryBuffer((uint)content.Length, out var buffer));
        byte* data;
        Com.Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Com.Method(buffer, 3))(buffer, &data, null, null));
        content.CopyTo(new Span<byte>(data, content.Length));
        ((delegate* unmanaged<nint, int>)Com.Method(buffer, 4))(buffer);
        Com.Check(((delegate* unmanaged<nint, uint, int>)Com.Method(buffer, 6))(buffer, (uint)content.Length));
        return buffer;
    }

    /// <summary>An empty buffer of Windows.</summary>
    public static nint Empty(uint size)
    {
        Com.Check(MFCreateMemoryBuffer(size, out var buffer));
        return buffer;
    }

    /// <summary>Tells an encoder something. Its answer matters only where it stands in the way.</summary>
    public static int Tell(nint transform, uint message, nint what = 0) => ((delegate* unmanaged<nint, uint, nint, int>)Com.Method(transform, 23))(transform, message, what);
}
