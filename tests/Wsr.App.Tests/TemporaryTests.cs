using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

[Collection(Alone.Name)]
public sealed class TemporaryTests
{
    [Fact]
    public void Look()
    {
        var root = Directory.CreateTempSubdirectory("wsr-temp").FullName;
        var (own, other) = (Path.Combine(root, "own"), Path.Combine(root, "other"));
        Directory.CreateDirectory(own); Directory.CreateDirectory(other);
        var somebody = DataHome.Me[..(DataHome.Me.LastIndexOf('-') + 1)] + "4711";
        Assert.False(Directory.Exists(DataHome.Shared));
        DataHome.Allow(DataHome.Shared, [DataHome.Me, somebody]);
        File.WriteAllText(Path.Combine(DataHome.Shared, "used by " + DataHome.Me), "1.0.0");
        File.WriteAllText(Path.Combine(DataHome.Shared, "used by " + somebody), "1.0.0");
        var (mine, his) = (new SecretStore(own), new SecretStore(other));
        mine.Write("openai", "sk-mine");
        his.Write("google", "sk-his");
        var code = DataHome.Logins(mine).Start();
        var logins = DataHome.Logins(his);
        Assert.True(logins.Join(code));
        logins.Write("google", "sk-his");
        Assert.Equal(("sk-mine", "sk-his"), (logins.Read("openai"), logins.Read("google")));
        Assert.Equal(0, Setup.Remove(own, silent: true, deleteData: true));
        Assert.Equal((null, "sk-his"), (DataHome.Logins(new SecretStore(other)).Read("openai"), DataHome.Logins(new SecretStore(other)).Read("google")));
        Assert.False(Directory.Exists(own));
        Assert.Equal([somebody], Folders.UsersOf(DataHome.Shared));
        Directory.Delete(DataHome.Shared, recursive: true);
        Directory.Delete(root, recursive: true);
    }
}
