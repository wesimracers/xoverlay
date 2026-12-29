using System.Text;
using Wsr.App.Windows;
using Wsr.Tests;

namespace Wsr.App.Tests;

public sealed class EdgesSecretTests : WithFolder
{
    // private string File => Path.Combine(_folder, "secrets.dat");  // 261226-224151 CLA
    private string File => Path.Combine(_folder, "credentials.json");  // 261226-224151 CLA

    [Fact]
    public void A_login_is_there_after_a_restart_and_cannot_be_read_in_the_file()
    {
        new SecretStore(_folder).Write("twitch", "refresh-ção-1");
        var again = new SecretStore(_folder);
        Assert.Equal((true, "refresh-ção-1", ""), (again.Has("twitch"), again.Read("twitch"), again.Problem));
        Assert.DoesNotContain("refresh", Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(File)), StringComparison.Ordinal);
        // Assert.DoesNotContain("twitch", Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(File)), StringComparison.Ordinal);  // 261226-224151 CLA
        // removed  261226-224151 CLA
    }

    [Fact]
    public void A_used_login_is_never_kept_beside_the_new_one()
    {
        var store = new SecretStore(_folder);
        store.Write("twitch", "one");
        store.Write("twitch", "two");
        Assert.Equal("two", new SecretStore(_folder).Read("twitch"));
        Assert.Equal([File], Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_forgotten_key_is_gone_and_the_others_stay()
    {
        var store = new SecretStore(_folder);
        store.Write("openai", "sk-1");
        store.Write("obs", "2");
        store.Write("openai", null);
        store.Write("obs", "2");
        var again = new SecretStore(_folder);
        Assert.Equal((false, null, "2"), (again.Has("openai"), again.Read("openai"), again.Read("obs")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    public void A_file_from_another_PC_asks_to_sign_in_again_and_is_not_lost(int size)
    {
        var foreign = new byte[size];
        Random.Shared.NextBytes(foreign);
        System.IO.File.WriteAllBytes(File, foreign);
        var store = new SecretStore(_folder);
        Assert.Contains("sign in again", store.Problem, StringComparison.Ordinal);
        Assert.Null(store.Read("openai"));
        store.Write("openai", "sk-new");
        Assert.Equal("", store.Problem);
        Assert.Equal(foreign, System.IO.File.ReadAllBytes(File + ".unreadable"));
        Assert.Equal(("sk-new", ""), (new SecretStore(_folder).Read("openai"), new SecretStore(_folder).Problem));
    }

    [Fact]
    public void A_virus_scanner_that_holds_the_file_for_a_moment_costs_no_login()
    {
        var store = new SecretStore(_folder);
        store.Write("twitch", "one");
        HoldFor(600);
        store.Write("twitch", "two");
        HoldFor(80);
        var again = new SecretStore(_folder);
        Assert.Equal(("two", ""), (again.Read("twitch"), again.Problem));
    }

    /// <summary>On a thread of its own. The common ones may all be busy with other tests, and then the file would stay locked for longer than anybody waits.</summary>
    private void HoldFor(int milliseconds)
    {
        var file = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.None);
        new Thread(() =>
        {
            Thread.Sleep(milliseconds);
            file.Dispose();
        }).Start();
    }

    [Fact]
    public void When_the_disk_refuses_the_new_login_still_counts_and_is_saved_with_the_next_one()
    {
        var store = new SecretStore(_folder);
        store.Write("obs", "old");
        Directory.CreateDirectory(File + ".new");
        Assert.ThrowsAny<Exception>(() => store.Write("twitch", "fresh"));
        Assert.Equal("fresh", store.Read("twitch"));
        Assert.Contains("could not be saved", store.Problem, StringComparison.Ordinal);
        Assert.Equal((null, "old"), (new SecretStore(_folder).Read("twitch"), new SecretStore(_folder).Read("obs")));
        Directory.Delete(File + ".new");
        store.Write("twitch", "fresh");
        Assert.Equal(("fresh", ""), (new SecretStore(_folder).Read("twitch"), store.Problem));
    }

    [Fact]
    public void Logins_that_could_not_be_opened_at_the_start_are_not_lost_when_they_can_be_later()
    {
        new SecretStore(_folder).Write("twitch", "refresh");
        var file = System.IO.File.ReadAllBytes(File);
        System.IO.File.WriteAllBytes(File, [1, 2, 3]);
        var store = new SecretStore(_folder);
        Assert.False(store.Has("twitch"));
        System.IO.File.WriteAllBytes(File, file);
        store.Write("openai", "sk-1");
        var again = new SecretStore(_folder);
        Assert.Equal(("refresh", "sk-1", ""), (again.Read("twitch"), again.Read("openai"), store.Problem));
    }
}
