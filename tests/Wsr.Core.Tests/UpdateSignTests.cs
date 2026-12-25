using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Update;
using Wsr.Sign;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The tool of the person who releases: what it signs is accepted by the app, and what would lock the users out is refused.</summary>
public sealed class UpdateSignTests : IDisposable
{
    private const string Password = "correct horse";
    private const int Quick = 1000;
    private static readonly Version Next = new(1, 4, 0);
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-sign").FullName;

    private string KeyFile => Path.Combine(_folder, "key.pem");

    private string Program(string content)
    {
        var file = Path.Combine(_folder, "wesimracers.exe");
        File.WriteAllText(file, content);
        return file;
    }

    [Fact]
    public async Task What_the_tool_signs_is_offered_fetched_and_installed_by_the_app()
    {
        var known = Release.MakeKey(KeyFile, Password, Quick);
        var program = Program($"a program that knows {known}");
        using (var key = Release.OpenKey(KeyFile, Password)) Release.Sign(program, Next, ["New: everything."], key, [known], DateTimeOffset.UtcNow);

        var old = new ProgramFile(Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "installed")).FullName, "wesimracers.exe"));
        File.WriteAllText(old.Path, "old");
        var web = new FakeWeb().On(UpdateNews.Address, _ => Answer("update.txt")).On($"{UpdateNews.Downloads}v1.4.0/wesimracers.exe", _ => Answer("wesimracers.exe"));
        var updater = new Updater(web, new UpdateSeal([known], UpdateSeal.DotNet), old, UpdateMemory.Load(_folder), new Version(1, 3, 4), new Version(10, 0, 26100), TimeProvider.System);
        await updater.LookAsync(default);
        Assert.Equal((Next, "New: everything."), (updater.State.News?.Version, updater.State.News?.Notes[0]));
        using (var held = await updater.FetchAsync(default)) updater.TakeOver();
        Assert.Equal(File.ReadAllText(program), File.ReadAllText(old.Path));

        Core.Net.WebAnswer Answer(string file) => new(200, [], new MemoryStream(File.ReadAllBytes(Path.Combine(_folder, file))));
    }

    [Fact]
    public void A_program_that_could_never_be_updated_again_is_not_signed()
    {
        var known = Release.MakeKey(KeyFile, Password, Quick);
        using var key = Release.OpenKey(KeyFile, Password);
        Assert.Contains("built before", Assert.Throws<ReleaseException>(() => Release.Sign(Program("built without a key"), Next, ["x"], key, [known], DateTimeOffset.UtcNow)).Message);
        Assert.Contains("do not know this key", Assert.Throws<ReleaseException>(() => Release.Sign(Program(known), Next, ["x"], key, [], DateTimeOffset.UtcNow)).Message);
        var huge = Program(known);
        using (var file = File.OpenWrite(huge)) file.SetLength(51 << 20);
        Assert.Contains("would not fetch", Assert.Throws<ReleaseException>(() => Release.Sign(huge, Next, ["x"], key, [known], DateTimeOffset.UtcNow)).Message);
        Assert.False(File.Exists(Path.Combine(_folder, "update.txt")));
    }

    [Fact]
    public void The_key_opens_only_with_its_password_and_is_never_replaced_or_put_into_the_source()
    {
        Release.MakeKey(KeyFile, Password, Quick);
        Assert.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----", File.ReadAllText(KeyFile));
        Assert.Throws<ReleaseException>(() => Release.OpenKey(KeyFile, "wrong horse"));
        Assert.Throws<ReleaseException>(() => Release.OpenKey(KeyFile + "x", Password));
        Assert.Throws<ReleaseException>(() => Release.MakeKey(KeyFile, Password));
        Directory.CreateDirectory(Path.Combine(_folder, "source", ".git"));
        Assert.Contains("inside the source code", Assert.Throws<ReleaseException>(() => Release.MakeKey(Path.Combine(_folder, "source", "keys", "key.pem"), Password)).Message);
    }

    [Fact]
    public void The_notes_of_a_version_come_from_the_list_of_changes()
    {
        const string changes = "# What is new\n- not this\n\n## 1.4.0\nSome words.\n- New: one.\r\n- Fixed: two.\n\n## 1.3.4\n- old";
        Assert.Equal(["New: one.", "Fixed: two."], Release.Notes(changes, Next));
        Assert.Contains("says nothing about 1.4", Assert.Throws<ReleaseException>(() => Release.Notes(changes, new Version(1, 4, 1))).Message);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
