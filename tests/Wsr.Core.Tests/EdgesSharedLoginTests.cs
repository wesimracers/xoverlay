using System.Text;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Two Windows users of one PC, each with a store of his own, and one folder between them.</summary>
public sealed class EdgesSharedLoginTests : WithFolder
{
    private readonly MemorySecrets _anna = new(), _ben = new();

    // private SharedLogins For(MemorySecrets own) => new(own, _folder, ["openai", "xai"]);  // 261227-163736 CLA
    private SharedLogins For(MemorySecrets own) => new(own, _folder, ["openai", "xai"], ["twitch", "drive"]);  // 261227-163736 CLA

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

    [Fact]
    public void One_sign_in_is_enough_for_whoever_has_switched_that_on()
    {
        _anna.Write("twitch", "t-1");
        _ben.Write("drive", "d-1");
        _ben.Write("twitch", "t-old");
        _ben.Write("xai", "typed in before the code");
        var (anna, ben) = (For(_anna), For(_ben));
        Assert.True(ben.Join(anna.Start()));
        anna.ShareSignIns(true);
        // Ben has not said yes yet.
        Assert.Equal(("t-old", null), (ben.Read("twitch"), anna.Read("drive")));
        ben.ShareSignIns(true);
        Assert.Equal("typed in before the code", anna.Read("xai"));
        Assert.Equal(("t-1", "d-1", true, true), (ben.Read("twitch"), anna.Read("drive"), anna.SharesSignIns, ben.SharesSignIns));
        // Whoever renews it renews it for both.
        ben.Write("twitch", "t-2");
        Assert.Equal("t-2", anna.Read("twitch"));
    }

    [Fact]
    public void Whoever_stops_sharing_sign_ins_never_goes_on_with_a_dead_one()
    {
        _anna.Write("twitch", "t-1");
        _anna.Write("drive", "d-1");
        var (anna, ben) = (For(_anna), For(_ben));
        Assert.True(ben.Join(anna.Start()));
        anna.ShareSignIns(true);
        ben.ShareSignIns(true);
        ben.Write("twitch", "t-2");
        anna.ShareSignIns(false);
        // The one that Ben has renewed stays with him, the one that is still hers goes with her.
        Assert.Equal((null, "d-1", false), (anna.Read("twitch"), anna.Read("drive"), anna.SharesSignIns));
        Assert.Equal(("t-2", null), (ben.Read("twitch"), ben.Read("drive")));
        ben.Leave();
        Assert.Equal(("t-2", false), (ben.Read("twitch"), ben.SharesSignIns));
    }
}
