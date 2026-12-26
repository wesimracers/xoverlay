using System.IO.Compression;
using System.Text;
using Wsr.Core.Backup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Keys and sign-ins: they lie nowhere open, all of them share one package, and none gets lost in it.</summary>
public sealed class BackupLoginTests : BackupRig
{
    private const string Steam = "steam/userdata/123/config/localconfig.vdf";

    /// <summary>Steam writes down every day what he has played, so the locked package is another one every day.</summary>
    private async Task Days(BackupDesk desk, int count)
    {
        for (var day = 0; day < count; day++)
        {
            Put(Steam, $"{_clock.Now:O}", daysAgo: 0);
            await NextDay(desk);
        }
    }

    private void Scenes(int count)
    {
        for (var i = 0; i < count; i++) Put($"roaming/obs-studio/basic/scenes/scene {i}.json", "years of work");
        Put("roaming/obs-studio/global.ini");
    }

    // ---- none gets lost ----

    /// <summary>OBS is installed anew, a stick is not there, or he does not want it in the backup for now. All of that is no reason to forget what is kept.</summary>
    [Theory]
    [InlineData("gone")]
    [InlineData("switched off")]
    [InlineData("off the list")]
    public async Task The_last_package_with_the_logins_of_a_program_stays(string how)
    {
        Scenes(40);
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        if (how == "gone") Directory.Delete(Path.Combine(Pc, "roaming", "obs-studio"), recursive: true);
        else if (how == "switched off") desk.Tick("obs", false);
        else desk.TakeOff("obs", withBackups: false);
        await Days(desk, 9);
        Assert.Equal(["Keys and sign-ins/2026-12-26 20.15.locked"], With("scene 1.json"));
        // Nothing new can push it out, so nobody asks him.
        Assert.Empty(desk.View.Asks);
        // He deletes it on purpose: then it goes like every old one.
        desk.TakeOff("obs", withBackups: true);
        await Done(desk);
        await Days(desk, 1);
        Assert.Empty(With("scene 1.json"));
    }

    /// <summary>OBS has forgotten its scenes and begins with an empty one.</summary>
    [Fact]
    public async Task A_program_that_has_lost_its_logins_waits_for_his_word()
    {
        Scenes(40);
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        Directory.Delete(Path.Combine(Pc, "roaming", "obs-studio", "basic"), recursive: true);
        Put("roaming/obs-studio/basic/scenes/Untitled.json", "{ }", daysAgo: 0);
        await Days(desk, 9);
        Assert.Equal(("OBS Studio", true, 1, 40), (Assert.Single(desk.View.Asks), Row(desk, "obs").Shrunk, Row(desk, "obs").Logins, Row(desk, "obs").LoginsBefore));
        Assert.Equal(("Keys and sign-ins/2026-12-26 20.15.locked", 0), (Assert.Single(With("scene 1.json")), With("Untitled.json").Length));
        Assert.Equal("One program is not kept any more", desk.Alarm?.Title);
        desk.Agree("obs");
        await Days(desk, 1);
        Assert.Equal((0, 1, false), (desk.View.Asks.Count, With("Untitled.json").Length, Row(desk, "obs").Shrunk));
    }

    [Fact]
    public async Task A_program_with_nothing_but_logins_is_asked_about_too()
    {
        for (var i = 0; i < 6; i++) Put($"roaming/TradingPaints Downloader/{i}.xml");
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        Assert.Equal((true, 6), (Row(desk, "trading-paints").IsKept, Row(desk, "trading-paints").FilesBefore));
        for (var i = 1; i < 6; i++) File.Delete(Path.Combine(Pc, "roaming", "TradingPaints Downloader", $"{i}.xml"));
        await Days(desk, 4);
        Assert.Equal(("Trading Paints", true, false), (Assert.Single(desk.View.Asks), Row(desk, "trading-paints").Shrunk, Row(desk, "trading-paints").IsKept));
        Assert.NotNull(desk.Alarm);
    }

    /// <summary>Another program holds a file just when the PC goes off. Nobody can look into it then, so it counts as a login. The next evening it is none any more.</summary>
    [Fact]
    public async Task A_file_that_nobody_could_look_into_once_is_not_forgotten()
    {
        var file = Put("mine/profile.json", "years of work");
        Put("mine/other.json");
        using var desk = Ready(withKeys: true);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            desk.Add(Path.Combine(Pc, "mine"));
            await Done(desk);
            await BackUp(desk);
        }
        Assert.Empty(With("profile.json"));
        await NextDay(desk);
        Assert.Equal(("mine/2026-12-27 20.15.zip", true, 0), (Assert.Single(With("profile.json")), Row(desk, "own:mine").IsKept, Row(desk, "own:mine").Logins));
    }

    // ---- what is one ----

    [Theory]
    [InlineData("<Password>hunter2-invented</Password>")]
    [InlineData("<add key=\"Password\" value=\"hunter2-invented\" />")]
    [InlineData("<Pass encoding=\"base64\">aHVudGVyMi1pbnZlbnRlZA==</Pass>")]
    [InlineData("password = \"P@$$w0rd!23\"")]
    [InlineData("password: \"a(9]Tz%kq2\"")]
    [InlineData("password := \"hunter2-invented\"")]
    [InlineData("Passwort: hunter2-invented")]
    [InlineData("Kennwort = hunter2-invented")]
    [InlineData("palavra-passe: hunter2-invented")]
    [InlineData("contraseña: hunter2-invented")]
    [InlineData("Connect-Nas -User max -Password hunter2-invented")]
    [InlineData("upload.exe --token hunter2-invented")]
    [InlineData("$s = ConvertTo-SecureString \"hunter2-invented\" -AsPlainText -Force")]
    [InlineData(@"net use Z: \\nas\sim hunter2-invented /user:max")]
    [InlineData("curl -u max:hunter2-invented https://example.com/x")]
    [InlineData("{\"settings\":{\"key\":\"live_123456789_AbCdEfGhIjKlMnOp\"}}")]
    [InlineData("bot.login(\"max\", \"oauth:abcdefghijklmnopqrstuvwx1234\")")]
    [InlineData("https://streamlabs.com/alert-box/v3/ABCDEF1234567890")]
    [InlineData("https://streamelements.com/overlay/60f0a1b2c3d4e5f6a7b8c9d0/abcdefghijklmnopqrstuvwx")]
    [InlineData("password 51:b:01000000D08C9DDF0115D1118C7A00C04FC297EB")]
    public void People_write_a_password_down_in_many_ways(string text) => Assert.True(LoginSense.HoldsLogin(text));

    [Theory]
    [InlineData("compass = north-west")]
    [InlineData("<Bypass>Forward</Bypass>")]
    [InlineData("<TokenCount>1234567</TokenCount>")]
    [InlineData(@"net use Z: \\nas\sim /persistent:yes")]
    [InlineData("net use Z: \\\\nas\\sim\nrobocopy C:\\a Z:\\a")]
    [InlineData("Connect-Nas -User max -Password $password")]
    [InlineData("<input type=\"password\" name=\"x\">")]
    [InlineData("password = \"$env:NAS_WORD\"")]
    public void And_these_are_none(string text) => Assert.False(LoginSense.HoldsLogin(text));

    /// <summary>Into some of the tools that we know a driver writes whatever he likes. Setups of games nobody reads.</summary>
    [Fact]
    public async Task A_password_in_a_tool_that_we_know_goes_locked_too()
    {
        Put("documents/AutoHotkey/keys.ahk", "password := \"hunter2-invented\"");
        Put("roaming/Elgato/StreamDeck/ProfilesV2/a.sdProfile/manifest.json", "{ \"Settings\": { \"token\": \"abcdefgh12345\" } }");
        Put("programs86/SimHub/PluginsData/Common/Chat.json", "{ \"AccessToken\": \"abcdefgh12345\" }");
        Put("programs86/SimHub/DashTemplates/mine/token.png");
        Put("documents/iRacing/app.ini", "password = of a private race");
        using var desk = Ready(withKeys: true);
        await BackUp(desk);
        const string locked = "Keys and sign-ins/2026-12-26 20.15.locked";
        Assert.Equal((locked, locked, locked, "SimHub/2026-12-26 20.15.zip", "iRacing/2026-12-26 20.15.zip"),
            (Assert.Single(With("keys.ahk")), Assert.Single(With("manifest.json")), Assert.Single(With("Chat.json")), Assert.Single(With("token.png")), Assert.Single(With("app.ini"))));
    }

    /// <summary>His own folder lies in the one of a game, so the same file goes along on two ways.</summary>
    [Fact]
    public async Task A_login_is_locked_on_whichever_way_it_goes_along()
    {
        Put("documents/iRacing/setups/shop/notes.txt", "Password: hunter2-invented");
        Put("documents/iRacing/app.ini");
        using var desk = Ready(withKeys: true);
        desk.Add(Path.Combine(Pc, "documents", "iRacing", "setups", "shop"));
        await Done(desk);
        await BackUp(desk);
        Assert.Equal(["Keys and sign-ins/2026-12-26 20.15.locked"], With("notes.txt"));
        Assert.Equal((1, 1), (Row(desk, "iracing").Logins, Row(desk, "own:shop").Logins));
    }

    /// <summary>The film of a stag party in "private". With it the locked package would be sent as a whole after every new login, and that is every day.</summary>
    [Fact]
    public async Task What_is_large_is_no_login_whatever_it_is_called()
    {
        var film = Put("mine/private/film.bin");
        using (var file = File.OpenWrite(film)) file.SetLength(9 << 20);
        Put("mine/private/login.json", "{ }");
        using var desk = Ready(withKeys: true);
        desk.Add(Path.Combine(Pc, "mine"));
        await Done(desk);
        await BackUp(desk);
        Assert.Equal(("mine/2026-12-26 20.15.zip", "Keys and sign-ins/2026-12-26 20.15.locked"), (Assert.Single(With("film.bin")), Assert.Single(With("login.json"))));
    }

    /// <summary>When the PC goes off nothing large is sent, whether it is locked or not. It follows after the next start.</summary>
    [Fact]
    public async Task At_the_end_of_the_day_a_large_locked_package_waits_too()
    {
        for (var i = 0; i < 9; i++)
            using (var file = File.OpenWrite(Put($"mine/private/{i}.bin"))) file.SetLength(7 << 20);
        Put("documents/iRacing/app.ini");
        using var desk = Ready(withKeys: true);
        desk.Add(Path.Combine(Pc, "mine"));
        await Done(desk);
        await desk.BackUpAtTheEndAsync(default);
        Assert.Equal((0, 1, true), (With("0.bin").Length, With("app.ini").Length, desk.View.IsOpen));
        await BackUp(desk);
        Assert.Equal((1, false), (With("0.bin").Length, desk.View.IsOpen));
    }

    /// <summary>What he has typed in for a shop is worth as much as a key for an AI.</summary>
    [Fact]
    public async Task The_login_at_a_shop_comes_along_with_its_add_on()
    {
        Put("own/shops/pit-lane/shop.json", "{ }");
        _secrets.Write("shop:pit-lane:name", "max");
        _secrets.Write("shop:pit-lane:password", "invented");
        // One of a shop that he has thrown out.
        _secrets.Write("shop:gone:password", "invented");
        using (var old = Ready(withKeys: true)) await BackUp(old);
        var code = _secrets.Read("backup-code")!;
        _secrets.All.Clear();
        using var desk = Ready(Path.Combine(_folder, "fresh"), "NEW");
        desk.FindBackups();
        await Done(desk);
        desk.Open(code);
        await Done(desk);
        desk.Compare();
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal(("max", "invented", false), (_secrets.Read("shop:pit-lane:name"), _secrets.Read("shop:pit-lane:password"), _secrets.Has("shop:gone:password")));
    }

    // ---- his code ----

    /// <summary>The PC has died while the program of the cloud was sending the last one, or Windows had forgotten the code and there was another one from then on.</summary>
    [Theory]
    [InlineData("cut off")]
    [InlineData("empty")]
    [InlineData("another code")]
    public async Task His_code_opens_the_newest_package_that_it_fits(string how)
    {
        _secrets.Write("anthropic", "sk-first");
        string code;
        using (var old = Ready(withKeys: true))
        {
            await BackUp(old);
            code = _secrets.Read("backup-code")!;
            _secrets.Write("anthropic", "sk-second");
            if (how == "another code") _secrets.Write("backup-code", null);
            await NextDay(old);
        }
        var newest = Path.Combine(Root, "RIG-1", Kept()[^1]);
        if (how == "cut off") File.WriteAllBytes(newest, File.ReadAllBytes(newest)[..^20]);
        if (how == "empty") File.WriteAllBytes(newest, []);
        _secrets.All.Clear();
        using var desk = Ready(Path.Combine(_folder, "fresh"), "NEW", withKeys: true);
        desk.FindBackups();
        await Done(desk);
        desk.Open(SpareCode.New());
        Assert.Equal("This code does not open it. Is it the one from that PC?", (await Done(desk)).Trouble);
        desk.Open(code);
        await Done(desk);
        var row = Back(desk, BackupPack.Keys);
        Assert.Equal(("", false, new DateTime(2026, 12, 26, 20, 15, 0, DateTimeKind.Utc)), (desk.View.Trouble, row.IsLocked, row.Chosen));
        desk.Compare();
        await Done(desk);
        desk.BringBack();
        await Done(desk);
        Assert.Equal("sk-first", _secrets.Read("anthropic"));
    }

    [Fact]
    public async Task The_page_with_the_code_does_not_lie_beside_what_it_opens()
    {
        _secrets.Write("anthropic", "sk-invented");
        var mine = Path.GetDirectoryName(Put("mine/a.json"))!;
        using var desk = Ready(withKeys: true);
        desk.Add(mine);
        await Done(desk);
        await BackUp(desk);
        Assert.StartsWith("Your backup lies there too", desk.SaveSheet(Shelf), StringComparison.Ordinal);
        Assert.StartsWith("This folder goes into the backup", desk.SaveSheet(mine), StringComparison.Ordinal);
        Assert.Equal((false, 0), (desk.View.KeepsCode, Directory.GetFiles(_folder, "*.txt", SearchOption.AllDirectories).Length));
        // He moves it there by himself, and calls it something else.
        var away = Directory.CreateDirectory(Path.Combine(_folder, "stick")).FullName;
        Assert.Equal("", desk.SaveSheet(away));
        File.Copy(Path.Combine(away, BackupSheet.FileName), Path.Combine(mine, "notes.txt"));
        await NextDay(desk);
        Assert.Equal(["Keys and sign-ins/2026-12-27 20.15.locked"], With("notes.txt"));
    }

    /// <summary>The same cloud, and another folder in it.</summary>
    [Fact]
    public async Task The_page_does_not_go_into_the_cloud_of_the_backup_either()
    {
        var cloud = Directory.CreateDirectory(Path.Combine(_folder, "OneDrive")).FullName;
        using var desk = Desk(clouds: () => [new CloudFolder("OneDrive", cloud)]);
        desk.Choose(BackupTo.Folder, Directory.CreateDirectory(Path.Combine(cloud, "backups")).FullName);
        desk.Look();
        await Done(desk);
        Assert.NotEqual("", desk.SaveSheet(Directory.CreateDirectory(Path.Combine(cloud, "letters")).FullName));
        Assert.Equal("", desk.SaveSheet(_folder));
    }
}
