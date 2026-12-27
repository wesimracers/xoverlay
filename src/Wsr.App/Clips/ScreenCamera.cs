using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Clips;

namespace Wsr.App.Clips;

/// <summary>
/// Takes pictures of one screen in the memory of the graphics card and turns them into the colours that its encoder wants. The processor never touches a pixel, and the game is not asked: it is what Windows shows there.
/// </summary>
internal sealed unsafe class ScreenCamera : IDisposable
{
    /// <summary>So many developed pictures can be on their way through the encoder at once.</summary>
    private const int Ready = 8;
    private readonly List<nint> _frames = [], _targets = [];
    private nint _device, _context, _output, _copier, _screen, _filmDevice, _filmContext, _list, _machine, _source;
    private int _next;

    /// <param name="monitor">As Windows calls it, "\\.\DISPLAY1". Empty = the main one.</param>
    /// <param name="sketch">Do not look at the screen: every picture is painted by <see cref="Paint"/>, in this size.</param>
    /// <param name="area">The part of the screen that goes into the film. What of it lies outside is left out.</param>
    public ScreenCamera(string monitor, uint perSecond, (uint Width, uint Height)? sketch = null, ClipArea area = default)
    {
        const uint ordinaryColours = 87;
        IsSketch = sketch is not null;
        try
        {
            Open(monitor);
            var note = sketch is { } size ? new Film32.CopyNote { Width = size.Width, Height = size.Height, Format = ordinaryColours } : Copier();
            (ScreenWidth, ScreenHeight) = (note.Width, note.Height);
            // Three monitors that a driver joins into one are wider than an encoder can be: then all of it gets smaller, or he films a part of it.
            Area = area.On((int)note.Width, (int)note.Height);
            var (wide, high) = Area.Film((int)note.Width, (int)note.Height);
            (Width, Height) = ((uint)wide, (uint)high);
            Prepare(note, perSecond);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public nint Device => _device;
    /// <summary>Of the graphics card.</summary>
    public string Card { get; private set; } = "";
    /// <summary>Its maker, as the list of encoders writes it: "VEN_10DE".</summary>
    public string Maker { get; private set; } = "";
    public uint Width { get; }
    public uint Height { get; }
    public uint ScreenWidth { get; }
    public uint ScreenHeight { get; }
    /// <summary>The part of the screen that is filmed, default = all of it.</summary>
    public ClipArea Area { get; }
    /// <summary>There is a picture.</summary>
    public bool Sees { get; private set; }
    public bool IsSketch { get; }

    private void Open(string monitor)
    {
        nint factory = 0, adapter = 0, output = 0;
        try
        {
            Com.Check(Film32.CreateDXGIFactory1(Film32.Factory, out factory));
            for (var card = 0u; ((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(factory, 12))(factory, card, &adapter) >= 0; card++)
            {
                for (var screen = 0u; ((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(adapter, 7))(adapter, screen, &output) >= 0; screen++)
                {
                    Film32.OutputNote note;
                    Com.Check(((delegate* unmanaged<nint, Film32.OutputNote*, int>)Com.Method(output, 7))(output, &note));
                    // The main one begins where Windows begins to count.
                    if (note.IsUsed != 0 && (monitor.Length == 0 ? note.Place is { Left: 0, Top: 0 } : new string(note.Name) == monitor))
                    {
                        Use(adapter, output);
                        return;
                    }
                    Com.Release(ref output);
                }
                Com.Release(ref adapter);
            }
            throw new ExternalException("This screen is not there.");
        }
        finally
        {
            Com.Release(ref output);
            Com.Release(ref adapter);
            Com.Release(ref factory);
        }
    }

    private void Use(nint adapter, nint output)
    {
        const int asGiven = 0;
        const uint withColours = 0x20, withFilm = 0x800, version = 7;
        Film32.AdapterNote note;
        Com.Check(((delegate* unmanaged<nint, Film32.AdapterNote*, int>)Com.Method(adapter, 8))(adapter, &note));
        (Card, Maker) = (new string(note.Name), $"VEN_{note.Vendor:X4}");
        var made = Film32.D3D11CreateDevice(adapter, asGiven, 0, withColours | withFilm, 0, 0, version, out _device, out _, out _context);
        if (made == Film32.NotForFilms) throw new ExternalException($"The graphics card of this screen ({Card}) cannot make films, or Windows has no driver for it.", made);
        Com.Check(made);
        // The encoder works on the same card from threads of its own.
        var threads = Com.Query(_device, Film32.ManyThreads);
        ((delegate* unmanaged<nint, int, int>)Com.Method(threads, 5))(threads, 1);
        Com.Release(ref threads);
        // A game takes all that the card has. These few microseconds must come through, or the film stutters.
        var graphics = Com.Query(_device, Film32.GraphicsDevice);
        ((delegate* unmanaged<nint, int, int>)Com.Method(graphics, 10))(graphics, 7);
        Com.Release(ref graphics);
        _output = Com.Query(output, Film32.Output1);
        _filmDevice = Com.Query(_device, Film32.FilmDevice);
        _filmContext = Com.Query(_context, Film32.FilmContext);
    }

    /// <summary>Windows copies the screen for us from here on.</summary>
    private Film32.CopyNote Copier()
    {
        nint copier;
        Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(_output, 22))(_output, _device, &copier));
        _copier = copier;
        Film32.CopyNote note;
        ((delegate* unmanaged<nint, Film32.CopyNote*, void>)Com.Method(_copier, 7))(_copier, &note);
        // Windows hands out the pictures of a turned screen as they lie in the card. Nobody races on one, and a black film would help nobody.
        const uint asItIs = 1;
        return note.Turned <= asItIs ? note : throw new ExternalException("A screen that is turned cannot be filmed. Choose another one.");
    }

    private nint Texture(uint width, uint height, uint format, uint uses)
    {
        var note = new Film32.TextureNote { Width = width, Height = height, Steps = 1, Layers = 1, Format = format, Samples = 1, Uses = uses };
        nint texture;
        Com.Check(((delegate* unmanaged<nint, Film32.TextureNote*, nint, nint*, int>)Com.Method(_device, 5))(_device, &note, 0, &texture));
        return texture;
    }

    private void Prepare(in Film32.CopyNote screen, uint perSecond)
    {
        const uint target = 0x20, source = 8, quick = 1, flat = 1;
        _screen = Texture(screen.Width, screen.Height, screen.Format, target | source);
        var film = new Film32.FilmNote { InUp = perSecond, InDown = 1, InWidth = screen.Width, InHeight = screen.Height, OutUp = perSecond, OutDown = 1, OutWidth = Width, OutHeight = Height, Usage = quick };
        nint list, machine, view;
        Com.Check(((delegate* unmanaged<nint, Film32.FilmNote*, nint*, int>)Com.Method(_filmDevice, 10))(_filmDevice, &film, &list));
        _list = list;
        Com.Check(((delegate* unmanaged<nint, nint, uint, nint*, int>)Com.Method(_filmDevice, 4))(_filmDevice, _list, 0, &machine));
        _machine = machine;
        var from = stackalloc uint[4] { 0, flat, 0, 0 };
        Com.Check(((delegate* unmanaged<nint, nint, nint, uint*, nint*, int>)Com.Method(_filmDevice, 8))(_filmDevice, _screen, _list, from, &view));
        _source = view;
        var to = stackalloc uint[4] { flat, 0, 0, 0 };
        for (var i = 0; i < Ready; i++)
        {
            _frames.Add(Frame());
            Com.Check(((delegate* unmanaged<nint, nint, nint, uint*, nint*, int>)Com.Method(_filmDevice, 9))(_filmDevice, _frames[i], _list, to, &view));
            _targets.Add(view);
        }
        // The screen has all colours from black to white, a film those of television.
        uint ofScreen = 0, ofFilm = (1 << 2) | (1 << 4);
        ((delegate* unmanaged<nint, nint, uint, uint*, void>)Com.Method(_filmContext, 28))(_filmContext, _machine, 0, &ofScreen);
        ((delegate* unmanaged<nint, nint, uint*, void>)Com.Method(_filmContext, 15))(_filmContext, _machine, &ofFilm);
        ((delegate* unmanaged<nint, nint, uint, uint, void>)Com.Method(_filmContext, 27))(_filmContext, _machine, 0, 0);
        if (!Area.IsWhole)
        {
            // Left, top, right and bottom of what is taken out of every picture.
            var part = stackalloc int[4] { Area.X, Area.Y, Area.X + Area.Width, Area.Y + Area.Height };
            ((delegate* unmanaged<nint, nint, uint, int, int*, void>)Com.Method(_filmContext, 30))(_filmContext, _machine, 0, 1, part);
        }
        // Some drivers sharpen and smooth without being asked.
        ((delegate* unmanaged<nint, nint, uint, int, void>)Com.Method(_filmContext, 37))(_filmContext, _machine, 0, 0);
    }

    /// <summary>Some encoders take only pictures that were made for them, and some drivers do not know that kind.</summary>
    private nint Frame()
    {
        const uint nv12 = 103, target = 0x20, forEncoder = 0x400;
        try
        {
            return Texture(Width, Height, nv12, target | forEncoder);
        }
        catch (ExternalException)
        {
            return Texture(Width, Height, nv12, target);
        }
    }

    /// <summary>Lays a picture of our own where that of the screen would be.</summary>
    /// <param name="dots">Blue, green, red and nothing, line by line.</param>
    public void Paint(ReadOnlySpan<uint> dots)
    {
        fixed (uint* from = dots) ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Com.Method(_context, 48))(_context, _screen, 0, null, from, ScreenWidth * sizeof(uint), 0);
        Sees = true;
    }

    /// <summary>Takes what the screen shows now, when that is something new.</summary>
    /// <returns>False when Windows has taken the screen away: another resolution, a question for the administrator, a game that takes it for itself. Try <see cref="Return"/>.</returns>
    public bool Look()
    {
        if (_copier == 0) return false;
        Film32.PictureNote note;
        nint picture;
        var result = ((delegate* unmanaged<nint, uint, Film32.PictureNote*, nint*, int>)Com.Method(_copier, 8))(_copier, 0, &note, &picture);
        if (result == Film32.NothingNew) return true;
        if (result == Film32.ScreenLost)
        {
            Com.Release(ref _copier);
            return false;
        }
        Com.Check(result);
        try
        {
            // Only the mouse has moved.
            if (note.Shown == 0 && Sees) return true;
            var texture = Com.Query(picture, Film32.Texture);
            ((delegate* unmanaged<nint, nint, nint, void>)Com.Method(_context, 47))(_context, _screen, texture);
            Com.Release(ref texture);
            Sees = true;
            return true;
        }
        finally
        {
            Com.Release(ref picture);
            ((delegate* unmanaged<nint, int>)Com.Method(_copier, 14))(_copier);
        }
    }

    /// <summary>Asks for the screen again.</summary>
    /// <returns>False as long as Windows does not give it.</returns>
    /// <exception cref="ExternalException">It has another size now: everything has to begin anew.</exception>
    public bool Return()
    {
        try
        {
            var note = Copier();
            return (note.Width, note.Height) == (ScreenWidth, ScreenHeight) ? true : throw new InvalidOperationException("The screen has another size.");
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    /// <summary>So many pictures may be in work at once, or the next one would overwrite the first.</summary>
    public static int MostInWork => Ready - 1;

    /// <summary>The picture in the colours of a film. It is good until <see cref="MostInWork"/> more have been made.</summary>
    public nint Develop()
    {
        var at = _next;
        _next = (_next + 1) % Ready;
        var stream = new Film32.FilmStream { On = 1, Now = _source };
        Com.Check(((delegate* unmanaged<nint, nint, nint, uint, uint, Film32.FilmStream*, int>)Com.Method(_filmContext, 53))(_filmContext, _machine, _targets[at], 0, 1, &stream));
        return _frames[at];
    }

    public void Dispose()
    {
        Com.Release(_targets);
        Com.Release(_frames);
        Com.Release(ref _source);
        Com.Release(ref _machine);
        Com.Release(ref _list);
        Com.Release(ref _filmContext);
        Com.Release(ref _filmDevice);
        Com.Release(ref _screen);
        Com.Release(ref _copier);
        Com.Release(ref _output);
        Com.Release(ref _context);
        Com.Release(ref _device);
    }
}
