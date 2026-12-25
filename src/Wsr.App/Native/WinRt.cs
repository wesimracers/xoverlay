using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Wsr.App.Native;

/// <summary>
/// The newer classes of Windows, used like all others through their tables of methods, see <see cref="Com"/>. 0 to 5 are the
/// same for all of them. Their ids and tables come from Microsoft's metadata, the NuGet package Microsoft.Windows.SDK.Contracts.
/// </summary>
internal static unsafe partial class WinRt
{
    private static readonly Guid Info = new("00000036-0000-0000-C000-000000000046"), Closable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");

    /// <summary>What a class offers without an object of it.</summary>
    public static nint Statics(string type, in Guid face)
    {
        var name = Text(type);
        try
        {
            Com.Check(RoGetActivationFactory(name, face, out var statics));
            return statics;
        }
        finally
        {
            Forget(name);
        }
    }

    /// <summary>A new object.</summary>
    public static nint Make(string type, in Guid face)
    {
        nint name = Text(type), made = 0;
        try
        {
            Com.Check(RoActivateInstance(name, out made));
            return Com.Query(made, face);
        }
        finally
        {
            Com.Release(ref made);
            Forget(name);
        }
    }

    // ---- texts ----

    public static nint Text(string value)
    {
        nint made;
        fixed (char* letters = value) Com.Check(WindowsCreateString(letters, (uint)value.Length, &made));
        return made;
    }

    public static void Forget(nint text) => _ = WindowsDeleteString(text);

    /// <summary>A property that is a text.</summary>
    public static string TextOf(nint instance, int number)
    {
        nint text;
        Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(instance, number))(instance, &text));
        uint length;
        var value = new string(WindowsGetStringRawBuffer(text, &length), 0, (int)length);
        Forget(text);
        return value;
    }

    // ---- other results ----

    /// <summary>A property or a result that is a number, a switch or a choice. What the method writes must not be larger than <typeparamref name="T"/>.</summary>
    public static T Get<T>(nint instance, int number) where T : unmanaged
    {
        T value = default;
        Com.Check(((delegate* unmanaged<nint, T*, int>)Com.Method(instance, number))(instance, &value));
        return value;
    }

    /// <summary>Objects may do something at once when their last user goes, for example end a connection: this asks them to.</summary>
    public static void Close(ref nint instance)
    {
        if (instance == 0) return;
        try
        {
            var closable = Com.Query(instance, Closable);
            ((delegate* unmanaged<nint, int>)Com.Method(closable, 6))(closable);
            Com.Release(ref closable);
        }
        catch (ExternalException)
        {
            // Then it ends when nobody uses it any more.
        }
        Com.Release(ref instance);
    }

    /// <summary>Waits until an operation has its result, which is its method 8.</summary>
    /// <param name="milliseconds">It is given up after that. Windows' own limits can be a minute.</param>
    public static void Finish(nint operation, int milliseconds, CancellationToken stop)
    {
        const int running = 0, completed = 1, tooLate = unchecked((int)0x800705B4);
        var info = Com.Query(operation, Info);
        try
        {
            for (var began = Environment.TickCount64; ;)
            {
                var state = Get<int>(info, 7);
                if (state == completed) return;
                if (state != running)
                {
                    var error = Get<int>(info, 8);
                    throw new ExternalException($"Windows ended it with error 0x{error:X8}.", error);
                }
                var isLate = Environment.TickCount64 - began > milliseconds;
                if (isLate || stop.IsCancellationRequested) ((delegate* unmanaged<nint, int>)Com.Method(info, 9))(info);
                stop.ThrowIfCancellationRequested();
                if (isLate) throw new ExternalException("Windows took too long.", tooLate);
                Thread.Sleep(5);
            }
        }
        finally
        {
            Com.Release(ref info);
        }
    }

    // ---- ids ----

    /// <summary>The kind of handler that gets a sender and what happened: TypedEventHandler.</summary>
    /// <param name="senderFace">The id of the interface that the class offers first.</param>
    public static Guid HandlerFor(string sender, in Guid senderFace, string happened, in Guid happenedFace) =>
        IdOf($"pinterface({{9de1c534-6ae1-11e0-84e1-18a905bcc53f}};rc({sender};{{{senderFace}}});rc({happened};{{{happenedFace}}}))");

    /// <summary>
    /// What is made for certain classes has no id in the metadata: it follows from its signature. Microsoft's rule, "The Windows
    /// Runtime type system, Guid generation for parameterized types": a name-based UUID of version 5 in a space of its own.
    /// </summary>
    [SuppressMessage("Security", "CA5350", Justification = "The rule asks for this one. It protects nothing.")]
    public static Guid IdOf(string signature)
    {
        var space = new Guid("11F47AD5-7B73-42C0-ABAE-878B1E16ADEE");
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData([.. space.ToByteArray(bigEndian: true), .. Encoding.UTF8.GetBytes(signature)], hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }

    [LibraryImport("combase")]
    private static partial int WindowsCreateString(char* text, uint length, nint* made);

    [LibraryImport("combase")]
    private static partial int WindowsDeleteString(nint text);

    [LibraryImport("combase")]
    private static partial char* WindowsGetStringRawBuffer(nint text, uint* length);

    [LibraryImport("combase")]
    private static partial int RoGetActivationFactory(nint type, in Guid contract, out nint factory);

    [LibraryImport("combase")]
    private static partial int RoActivateInstance(nint type, out nint made);
}

/// <summary>
/// A handler of ours for an event of Windows with a sender and what happened. Windows calls it from threads of its own, also at
/// the moment when we take it away: so its memory stays until the last of both sides has let go, and after <see cref="Dispose"/>
/// nobody of ours is called any more.
/// </summary>
internal sealed unsafe class WinRtHandler : IDisposable
{
    private const int NoSuchFace = unchecked((int)0x80004002);
    /// <summary>The second one only says that it may be called from any thread.</summary>
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046"), Agile = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly nint* Methods = MakeTable();
    private readonly Guid _face;
    private readonly Action<nint, nint> _happened;
    private Body* _body;
    private volatile bool _closed;
    private bool _failed;

    private struct Body
    {
        public nint* Methods;
        public int References;
        public GCHandle<WinRtHandler> Owner;
    }

    /// <param name="face">Id of this kind of handler, see <see cref="WinRt.HandlerFor"/>.</param>
    /// <param name="happened">Gets sender and event as they are: only valid during the call, and any thread.</param>
    public WinRtHandler(in Guid face, Action<nint, nint> happened)
    {
        (_face, _happened) = (face, happened);
        _body = (Body*)NativeMemory.Alloc((nuint)sizeof(Body));
        *_body = new Body { Methods = Methods, References = 1, Owner = new GCHandle<WinRtHandler>(this) };
    }

    public nint Pointer => (nint)_body;

    public void Dispose()
    {
        _closed = true;
        if (_body != null) Drop(_body);
        _body = null;
    }

    private static nint* MakeTable()
    {
        var table = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        table[0] = (nint)(delegate* unmanaged<Body*, Guid*, nint*, int>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged<Body*, uint>)&AddReference;
        table[2] = (nint)(delegate* unmanaged<Body*, uint>)&Release;
        table[3] = (nint)(delegate* unmanaged<Body*, nint, nint, int>)&Invoke;
        return table;
    }

    private static uint Drop(Body* self)
    {
        var left = Interlocked.Decrement(ref self->References);
        if (left > 0) return (uint)left;
        self->Owner.Dispose();
        NativeMemory.Free(self);
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterface(Body* self, Guid* wanted, nint* found)
    {
        var fits = *wanted == Unknown || *wanted == Agile || *wanted == self->Owner.Target._face;
        *found = fits ? (nint)self : 0;
        if (fits) Interlocked.Increment(ref self->References);
        return fits ? 0 : NoSuchFace;
    }

    [UnmanagedCallersOnly]
    private static uint AddReference(Body* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly]
    private static uint Release(Body* self) => Drop(self);

    /// <summary>An exception must not leave it: Windows would end the whole app.</summary>
    [UnmanagedCallersOnly]
    private static int Invoke(Body* self, nint sender, nint happened)
    {
        try
        {
            var owner = self->Owner.Target;
            if (!owner._closed) owner._happened(sender, happened);
        }
        catch (Exception error)
        {
            // Such events may come a hundred times a second. The first one is enough for the diary.
            if (!Interlocked.Exchange(ref self->Owner.Target._failed, true)) Core.Util.Log.Error("an event of Windows", error);
        }
        return 0;
    }
}
