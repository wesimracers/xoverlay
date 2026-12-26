using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Update;

namespace Wsr.Sign;

/// <summary>Something the person who releases can put right.</summary>
internal sealed class ReleaseException(string message) : Exception(message);

/// <summary>Makes the keys and signs a release. Everything that can go wrong for the users is noticed here, before it is published.</summary>
internal static class Release
{
    private const int DaysValid = 365;
    private static readonly Version LeastWindows = new(10, 0, 19041);

    /// <summary>Writes a new private key, locked with the password, and returns its public half.</summary>
    /// <param name="rounds">Work for whoever tries out passwords. Only tests take fewer.</param>
    public static string MakeKey(string file, string password, int rounds = 600_000)
    {
        if (File.Exists(file)) throw new ReleaseException($"There is a key already: {file}.");
        for (var folder = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(file))!); folder is not null; folder = folder.Parent)
            if (Path.Exists(Path.Combine(folder.FullName, ".git"))) throw new ReleaseException("A private key must never lie inside the source code. Choose another folder.");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file, key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, rounds)));
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    public static ECDsa OpenKey(string file, string password)
    {
        if (!File.Exists(file)) throw new ReleaseException($"There is no key at {file}.");
        var key = ECDsa.Create();
        try
        {
            key.ImportFromEncryptedPem(File.ReadAllText(file), password);
            return key;
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            key.Dispose();
            throw new ReleaseException("The password does not open this key.");
        }
    }

    /// <summary>The lines about one version in docs/CHANGES.md: "## 1.4.0" and then "- " for each.</summary>
    public static IReadOnlyList<string> Notes(string changes, Version version)
    {
        if (version.IsTrial()) throw new ReleaseException("All trial builds before 0.1.0 were called 1.0.0, so every app takes this number for the oldest of all. Take 1.0.1.");
        var part = changes.ReplaceLineEndings("\n").Split('\n').SkipWhile(line => line.Trim() != $"## {version}").Skip(1).TakeWhile(line => !line.StartsWith('#'));
        string[] notes = [.. part.Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..].Trim())];
        return notes.Length > 0 ? notes : throw new ReleaseException($"docs/CHANGES.md says nothing about {version}. Write \"## {version}\" there, and below it a line with \"- \" for everything that is new.");
    }

    /// <summary>Writes "update.txt" beside the program file.</summary>
    /// <param name="keys">Public keys that the apps know.</param>
    public static UpdateNews Sign(string program, Version version, IReadOnlyList<string> notes, ECDsa key, IReadOnlyList<string> keys, DateTimeOffset now)
    {
        var content = File.ReadAllBytes(program);
        var own = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        if (!keys.Contains(own)) throw new ReleaseException("The apps do not know this key: its public half is not in update-keys.txt.");
        if (content.AsSpan().IndexOf(Encoding.ASCII.GetBytes(own)) < 0) throw new ReleaseException("This program file was built before your key was in update-keys.txt. It could never be updated, so it must not be released. Build it again.");
        var news = new UpdateNews(version, now, now.AddDays(DaysValid), LeastWindows, $"{UpdateNews.Downloads}v{version}/wesimracers.exe", content.Length, Convert.ToHexStringLower(SHA256.HashData(content)), notes);
        var file = UpdateSeal.Close(key, JsonSerializer.SerializeToUtf8Bytes(news, UpdateJson.Default.UpdateNews));
        if (new UpdateSeal(keys, UpdateSeal.DotNet).Open(file) is null) throw new ReleaseException("The apps would not fetch this file. Is it really the program?");
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, "update.txt"), file);
        return news;
    }
}
