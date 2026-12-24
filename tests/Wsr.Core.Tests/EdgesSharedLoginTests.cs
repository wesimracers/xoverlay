using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>Two Windows users of one PC, each with a store of his own, and one folder between them.</summary>
public sealed class EdgesSharedLoginTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-edges-").FullName;
    private readonly OwnStore _anna = new(), _ben = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private SharedLogins For(OwnStore own) => new(own, _folder, ["openai", "xai"]);

    [Fact]
    public void Whoever_types_the_code_uses_the_same_keys_from_then_on()
    {
        _anna.Write("openai", "sk-anna");
        var anna = For(_anna);
        var code = anna.Start();
        var ben = For(_ben);
        Assert.False(ben.Has("openai"));
        Assert.True(ben.Join(code.ToLowerInvariant().Replace('-', ' ').Replace('0', 'o')));
        Assert.Equal(("sk-anna", ""), (ben.Read("openai"), ben.Problem));
        ben.Write("openai", "sk-new");
        ben.Write("xai", "xai-ben");
        Assert.Equal(("sk-new", "xai-ben"), (anna.Read("openai"), anna.Read("xai")));
    }

    [Fact]
    public void A_login_that_renews_itself_stays_with_its_user()
    {
        _anna.Write("twitch", "refresh-anna");
        var anna = For(_anna);
        var ben = For(_ben);
        Assert.True(ben.Join(anna.Start()));
        Assert.False(ben.Has("twitch"));
        ben.Write("twitch", "refresh-ben");
        Assert.Equal(("refresh-anna", "refresh-ben"), (anna.Read("twitch"), _ben.Read("twitch")));
    }

    [Fact]
    public void Without_the_code_the_file_tells_nothing_and_cannot_be_changed_unseen()
    {
        _anna.Write("openai", "sk-anna");
        var anna = For(_anna);
        anna.Start();
        var file = Assert.Single(Directory.GetFiles(_folder));
        Assert.DoesNotContain("sk-anna", Encoding.Latin1.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);
        Assert.False(For(_ben).Join("00000-00000-00000-00000-00000"));
        Assert.False(For(_ben).Join(""));
        Assert.True(For(_ben).Found);
        var bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        Assert.Contains("cannot be opened", anna.Problem, StringComparison.Ordinal);
        Assert.Equal("sk-anna", anna.Read("openai"));
    }

    [Fact]
    public void A_new_code_locks_out_whoever_has_the_old_one()
    {
        var anna = For(_anna);
        var ben = For(_ben);
        Assert.True(ben.Join(anna.Start()));
        anna.Write("openai", "sk-1");
        var code = anna.Start();
        anna.Write("openai", "sk-2");
        Assert.Contains("present code", ben.Problem, StringComparison.Ordinal);
        Assert.Null(ben.Read("openai"));
        // What he enters now is his own and does not damage the shared keys.
        ben.Write("openai", "sk-ben");
        Assert.Equal(("sk-2", "sk-ben"), (anna.Read("openai"), ben.Read("openai")));
        Assert.True(ben.Join(code));
        Assert.Equal("sk-2", ben.Read("openai"));
    }

    [Fact]
    public void Who_leaves_keeps_the_keys_and_a_removed_key_does_not_come_back()
    {
        _anna.Write("openai", "sk-old");
        var anna = For(_anna);
        var ben = For(_ben);
        Assert.True(ben.Join(anna.Start()));
        ben.Write("xai", "xai-1");
        anna.Write("openai", null);
        Assert.False(anna.Has("openai"));
        ben.Leave();
        Assert.Equal((null, "xai-1"), (ben.Code, ben.Read("xai")));
        ben.Write("xai", "xai-2");
        Assert.Null(anna.Read("xai"));
    }

    [Fact]
    public void Whoever_stops_sharing_takes_his_own_keys_away_from_the_others_and_can_begin_again()
    {
        _anna.Write("openai", "sk-anna");
        var anna = For(_anna);
        var ben = For(_ben);
        Assert.True(ben.Join(anna.Start()));
        ben.Write("xai", "xai-ben");
        anna.Leave();
        // Nobody goes on using her credit. What Ben has typed in himself he still has.
        Assert.Equal((null, "xai-ben", ""), (ben.Read("openai"), ben.Read("xai"), ben.Problem));
        Assert.Equal(("sk-anna", "xai-ben"), (anna.Read("openai"), anna.Read("xai")));
        ben.Leave();
        Assert.Equal((false, null, null), (anna.Found, anna.Code, ben.Code));
        Assert.True(ben.Join(anna.Start()));
        Assert.Equal("sk-anna", ben.Read("openai"));
    }

    private sealed class OwnStore : ISecretStore
    {
        private readonly Dictionary<string, string> _secrets = [];

        public bool Has(string name) => _secrets.ContainsKey(name);

        public string? Read(string name) => _secrets.GetValueOrDefault(name);

        public void Write(string name, string? value)
        {
            if (value is null) _secrets.Remove(name);
            else _secrets[name] = value;
        }
    }
}
