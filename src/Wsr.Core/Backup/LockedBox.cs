using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Wsr.Core.Backup;

/// <summary>
/// What nobody but the driver may read, although it lies on somebody else's server: keys, and files of other programs in which a login stands. It opens with his code alone, on every PC. Windows' own protection would
/// open it on this one only, and that is the one that is gone when a backup is needed.
/// </summary>
/// <remarks>
/// The file: a name with a version, how often the code was stirred, salt, and then the content in pieces of a megabyte, each with a seal of its own (AES-GCM). So a package of any size needs no more memory than one
/// piece. The number of a piece, and whether it is the last one, go into its seal: nobody can change their order, or cut the end off. Every file has a salt of its own and with it a key of its own, so the same number
/// never meets the same key twice. The first version had one piece and one seal for all of it.
/// </remarks>
public static class LockedBox
{
    private const int Rounds = 600_000, FewestRounds = 100_000, MostRounds = 10_000_000, SaltLength = 16, NonceLength = 12, TagLength = 16, KeyLength = 32, Piece = 1 << 20;

    private static ReadOnlySpan<byte> Mark => "WSRLOCK2"u8;
    private static ReadOnlySpan<byte> FirstMark => "WSRLOCK1"u8;

    private static int Head => Mark.Length + sizeof(int) + SaltLength;

    /// <summary>What is written into it comes out locked. The file is whole when this is closed.</summary>
    /// <param name="target">It stays open.</param>
    public static Stream Close(Stream target, string code)
    {
        var head = new byte[Head];
        Mark.CopyTo(head);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(Mark.Length), Rounds);
        RandomNumberGenerator.Fill(head.AsSpan(Mark.Length + sizeof(int)));
        target.Write(head);
        return new Closing(target, KeyFrom(code, head.AsSpan(Mark.Length + sizeof(int)), Rounds), head);
    }

    /// <summary>Null when the code does not fit, or when the file was cut or changed. What turns out to be damaged further inside is an <see cref="InvalidDataException"/> when it is read.</summary>
    /// <param name="file">It is closed together with the result, and stays open when there is none.</param>
    public static Stream? Open(Stream file, string code)
    {
        var head = new byte[Head];
        if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) return null;
        var rounds = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(Mark.Length));
        // A number that somebody else has written there must not let this PC reckon for an hour.
        if (rounds is < FewestRounds or > MostRounds) return null;
        var isFirst = head.AsSpan().StartsWith(FirstMark);
        if (!isFirst && !head.AsSpan().StartsWith(Mark)) return null;
        var key = KeyFrom(code, head.AsSpan(Mark.Length + sizeof(int)), rounds);
        try
        {
            return isFirst ? OpenFirst(file, key, head) : new Opened(file, key, head);
        }
        catch (Exception error) when (error is CryptographicException or InvalidDataException)
        {
            return null;
        }
    }

    private static MemoryStream OpenFirst(Stream file, byte[] key, byte[] head)
    {
        var rest = new byte[Math.Max(NonceLength + TagLength, file.Length - Head)];
        file.ReadExactly(rest);
        file.Dispose();
        var content = new byte[rest.Length - NonceLength - TagLength];
        using var seal = new AesGcm(key, TagLength);
        seal.Decrypt(rest.AsSpan(0, NonceLength), rest.AsSpan(NonceLength + TagLength), rest.AsSpan(NonceLength, TagLength), content, head.AsSpan(0, Mark.Length + sizeof(int)));
        return new MemoryStream(content);
    }

    private static byte[] KeyFrom(string code, ReadOnlySpan<byte> salt, int rounds) => Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), salt, rounds, HashAlgorithmName.SHA256, KeyLength);

    private static void Number(Span<byte> nonce, long piece, bool isLast)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(nonce, piece);
        nonce[sizeof(long)] = isLast ? (byte)1 : (byte)0;
    }

    private abstract class Pieces(byte[] key, byte[] head) : Stream
    {
        protected readonly AesGcm Seal = new(key, TagLength);
        protected readonly byte[] Head = head, Plain = new byte[Piece], Locked = new byte[Piece + TagLength];

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Seal.Dispose();
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(Plain);
            base.Dispose(disposing);
        }
    }

    private sealed class Closing(Stream target, byte[] key, byte[] head) : Pieces(key, head)
    {
        private long _piece;
        private int _used;
        private bool _isWhole;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (buffer.Length > 0)
            {
                // A full one waits until more comes: it could be the last.
                if (_used == Piece) Put(isLast: false);
                var count = Math.Min(buffer.Length, Piece - _used);
                buffer[..count].CopyTo(Plain.AsSpan(_used));
                _used += count;
                buffer = buffer[count..];
            }
        }

        private void Put(bool isLast)
        {
            Span<byte> nonce = stackalloc byte[NonceLength];
            Number(nonce, _piece++, isLast);
            Seal.Encrypt(nonce, Plain.AsSpan(0, _used), Locked.AsSpan(0, _used), Locked.AsSpan(_used, TagLength), Head);
            target.Write(Locked.AsSpan(0, _used + TagLength));
            _used = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_isWhole && disposing) Put(isLast: true);
            _isWhole = true;
            base.Dispose(disposing);
        }
    }

    private sealed class Opened : Pieces
    {
        private readonly Stream _file;
        private readonly long _pieces;
        private long _held = -1, _at;
        private int _size;

        public Opened(Stream file, byte[] key, byte[] head) : base(key, head)
        {
            var all = file.Length - head.Length;
            (_file, _pieces) = (file, (all + Piece + TagLength - 1) / (Piece + TagLength));
            Length = all - (_pieces * TagLength);
            if (_pieces == 0 || Length < 0) throw new InvalidDataException("It is cut off.");
            // The end says whether the code fits and whether all of it is there.
            Hold(_pieces - 1);
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length { get; }
        public override long Position { get => _at; set => _at = value; }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override long Seek(long offset, SeekOrigin origin) => _at = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _at + offset, _ => Length + offset };

        public override int Read(Span<byte> buffer)
        {
            if (_at >= Length || buffer.Length == 0) return 0;
            Hold(_at / Piece);
            var from = (int)(_at % Piece);
            var count = Math.Min(buffer.Length, _size - from);
            Plain.AsSpan(from, count).CopyTo(buffer);
            _at += count;
            return count;
        }

        private void Hold(long piece)
        {
            if (piece == _held) return;
            _held = -1;
            _file.Position = Head.Length + (piece * (Piece + TagLength));
            var count = _file.ReadAtLeast(Locked, Locked.Length, throwOnEndOfStream: false) - TagLength;
            if (count < 0) throw new InvalidDataException("It is cut off.");
            Span<byte> nonce = stackalloc byte[NonceLength];
            Number(nonce, piece, piece == _pieces - 1);
            try
            {
                Seal.Decrypt(nonce, Locked.AsSpan(0, count), Locked.AsSpan(count, TagLength), Plain.AsSpan(0, count), Head);
            }
            catch (CryptographicException error)
            {
                throw new InvalidDataException("A piece of it is damaged.", error);
            }
            (_held, _size) = (piece, count);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _file.Dispose();
            base.Dispose(disposing);
        }
    }
}
