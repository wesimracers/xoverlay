using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Settings, laps and races alone or together with other Windows users of this PC. What is shared lies in one folder under
/// ProgramData. Its permissions name exactly the people who may use it, so they are the list of them too. Every user may make
/// such a folder: no administrator is needed. The change itself happens at the next start, see <see cref="Folders"/>.
/// </summary>
internal sealed class DataHome : IDataHome
{
    /// <summary>One for the whole PC.</summary>
    public static readonly string Shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "wesimracers");
    /// <summary>Id of this Windows user.</summary>
    public static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    private const string Windows = "S-1-5-18", Administrators = "S-1-5-32-544";
    private const string TheOthers = "The others switch it on too, each in his own Windows account: at the first start of wesimracers, or here on the page General.";
    private readonly AppHost _app;
    private readonly SharedLogins _logins;
    /// <summary>Every part of the app reads its keys when it starts.</summary>
    private bool _hasNewKeys;

    /// <summary>These never change by themselves, so several can use the same ones. The password of OBS does not either, but every Windows user has an OBS of his own.</summary>
    // public static SharedLogins Logins(ISecretStore own) => new(own, Shared, ["openai", "anthropic", "google", "xai", "youtube-key", "discord"]);  // 261227-163736 CLA
    public static SharedLogins Logins(ISecretStore own) => new(own, Shared, ["openai", "anthropic", "google", "xai", "youtube-key", "discord"],  // 261227-163736 CLA
        ["openai-plan", "openai-plan-app", "twitch", "youtube", "google-drive", "google-client", "pulsoid-widget"]);

    /// <param name="logins">Keys that may go along.</param>
    public DataHome(AppHost app, SharedLogins logins)
    {
        (_app, _logins) = (app, logins);
        Look();
    }

    public IReadOnlyList<WindowsUser> OtherUsers => field ??= Program.StaysInItsFolder ? [] : [.. FindUsers().Where(user => user.Id != Me)];

    public IReadOnlyList<WindowsUser> SharedBy => Program.StaysInItsFolder || _app.Folders.Data == Shared || People(Shared) is null ? [] : OthersWhoUseIt();

    public Sharing Now { get; private set; } = Sharing.Nobody;

    public bool WaitsForStart { get; private set; }

    public string Code => WantsCode ? "" : _logins.Code ?? "";

    public bool WantsCode => Now.With.Count > 0 && _logins.Found && (_logins.Code is null || _logins.Problem.Length > 0);

    public bool Enter(string code)
    {
        var fits = _logins.Join(code);
        _hasNewKeys |= fits;
        Look();
        return fits;
    }

    private void Look()
    {
        var shares = !Program.StaysInItsFolder && DataPlace.Load(_app.Folders.Own).Shares;
        // Now = shares ? new Sharing([.. (People(Shared) ?? []).Where(id => id != Me)], _logins.Code is not null) : Sharing.Nobody;  // 261227-163736 CLA
        Now = shares ? new Sharing([.. (People(Shared) ?? []).Where(id => id != Me)], _logins.Code is not null, _logins.SharesSignIns) : Sharing.Nobody;  // 261227-163736 CLA
        // WaitsForStart = (shares ? Shared : _app.Folders.Own) != _app.Folders.Data;  // 261227-163736 CLA
        WaitsForStart = _hasNewKeys || (shares ? Shared : _app.Folders.Own) != _app.Folders.Data;  // 261227-163736 CLA
    }

    public string Change(Sharing wish)
    {
        try
        {
            return wish.With.Count == 0 ? Part() : Join(wish);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("sharing", error);
            return "Windows did not allow it. Nothing has changed.";
        }
        finally
        {
            Look();
        }
    }

    private string Part()
    {
        _logins.Leave();
        Wish(shares: false);
        if (DataPlace.Load(_app.Folders.Own).IsIn) return "From the next start of wesimracers on you are on your own again. You keep everything as it is now.";
        // He has changed his mind before he ever used it.
        Folders.Leave(Shared, Me);
        return "";
    }

    private string Join(Sharing wish)
    {
        var there = Directory.Exists(Shared) ? People(Shared) : [];
        if (there is null) return "Others on this PC share their settings already, and those are closed to you. One of them can switch your name on at this place in his wesimracers.";
        var shares = DataPlace.Load(_app.Folders.Own).Shares;
        // Whoever joins does not decide about those who are there already.
        List<string> invited = [Me, .. wish.With, .. shares ? [] : there];
        Allow(Shared, invited);
        Folders.KeepOnly(Shared, invited);
        Wish(shares: true);
        if (wish.Logins != Now.Logins) return ShareLogins(wish.Logins);
        if (wish.SignIns != Now.SignIns) return ShareSignIns(wish.SignIns);
        if (shares || _app.Folders.Data == Shared) return wish.With.Except(there).Any() ? $"Done. {TheOthers}" : "";
        if (OthersWhoUseIt() is not { Count: > 0 } others) return $"From the next start of wesimracers on you share your settings. {TheOthers}";
        // The questions of the first start have been answered by somebody else.
        if (_app.FirstStart) _app.Do(new AppCommand(CommandKind.StartAgain));
        return $"From the next start of wesimracers on you use the settings of {Format.List([.. others.Select(user => user.Name)])}. Yours are kept.";
    }

    private void Wish(bool shares)
    {
        var place = DataPlace.Load(_app.Folders.Own);
        place.Shares = shares;
        place.Save(_app.Folders.Own);
    }

    private string ShareLogins(bool on)
    {
        if (on) return $"The others type in this code once, at this place in their own wesimracers: {_logins.Start()}";
        _logins.Leave();
        return "Your keys are your own again.";
    }

    private string ShareSignIns(bool on)
    {
        _logins.ShareSignIns(on);
        _hasNewKeys = true;
        return on ? "Switch it on in the other Windows accounts too. From then on one sign-in is enough for all of them." : "Your sign-ins are your own again. Where somebody else has signed in last, please sign in anew.";
    }

    // ---- people ----

    private static List<WindowsUser> OthersWhoUseIt() => [.. Folders.UsersOf(Shared).Where(id => id != Me).Select(id => new WindowsUser(id, NameOf(id) ?? "")).Where(user => user.Name.Length > 0)];

    /// <summary>Everybody who has a folder of his own on this PC. Windows' helper accounts have low numbers or no name.</summary>
    internal static List<WindowsUser> FindUsers()
    {
        var users = new List<WindowsUser>();
        using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        foreach (var id in list?.GetSubKeyNames() ?? [])
            if (IsPerson(id) && NameOf(id) is { } name && !name.StartsWith("defaultuser", StringComparison.OrdinalIgnoreCase)) users.Add(new WindowsUser(id, name));
        return users;
    }

    /// <summary>Null when the account is gone and only its folder is left.</summary>
    private static string? NameOf(string id)
    {
        try
        {
            return new SecurityIdentifier(id).Translate(typeof(NTAccount)).Value.Split('\\')[^1];
        }
        catch (SystemException)
        {
            return null;
        }
    }

    private static bool IsPerson(string id) =>
        id.StartsWith("S-1-12-1-", StringComparison.Ordinal) || (id.StartsWith("S-1-5-21-", StringComparison.Ordinal) && int.TryParse(id[(id.LastIndexOf('-') + 1)..], out var number) && number >= 1000);

    /// <summary>
    /// Ids of the people who may use the folder. Null when this user is not one of them, when it does not exist, and when a
    /// stranger has made it: everybody can put a folder there, and its owner could let himself in at any time. Ours never
    /// lets in a group: nobody would see on the page that "Everyone" is in the list.
    /// </summary>
    internal static List<string>? People(string folder)
    {
        try
        {
            var directory = new DirectoryInfo(folder);
            var rights = directory.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            List<string> people = [.. rights.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(rule => rule.IdentityReference.Value).Where(id => id is not (Windows or Administrators))];
            var owner = rights.GetOwner(typeof(SecurityIdentifier))?.Value ?? "";
            return people.Contains(Me) && people.TrueForAll(id => id == Me || IsPerson(id)) && (people.Contains(owner) || owner is Windows or Administrators) && directory.LinkTarget is null ? people : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lets in exactly these people, Windows itself and administrators.</summary>
    internal static unsafe void Allow(string folder, IEnumerable<string> people)
    {
        const InheritanceFlags everythingInside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var me = new SecurityIdentifier(Me);
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        rules.SetOwner(me);
        foreach (var id in people.Append(Windows).Append(Administrators).Distinct())
            rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id), FileSystemRights.FullControl, everythingInside, PropagationFlags.None, AccessControlType.Allow));
        if (!Directory.Exists(folder))
        {
            new DirectoryInfo(folder).Create(rules);
            return;
        }
        // Without the owner and the lists of what lies inside, whoever has to go could still open what he has written, or let himself in again.
        const uint ownerAndPeople = 0x80000005;
        const int file = 1, never = 1;
        var list = new RawSecurityDescriptor(rules.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl!;
        byte[] owner = new byte[me.BinaryLength], who = new byte[list.BinaryLength];
        me.GetBinaryForm(owner, 0);
        list.GetBinaryForm(who, 0);
        int error;
        fixed (byte* first = owner, second = who) error = Advapi32.TreeResetSecurity(folder, file, ownerAndPeople, first, null, second, null, keepOwnLists: 0, progress: 0, never, args: 0);
        if (error != 0) throw new IOException($"The list of people could not be changed ({error}).");
    }
}
