using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Settings, laps and races alone or together with other Windows users of this PC. What is shared lies in one folder under
/// ProgramData. Its permissions name exactly the people who share it, so they are the list of them too. Every user may make
/// such a folder: no administrator is needed. The change itself happens at the next start, see <see cref="Folders"/>.
/// </summary>
/// <param name="logins">Keys that may go along.</param>
internal sealed class DataHome(AppHost app, SharedLogins logins) : IDataHome
{
    /// <summary>One for the whole PC.</summary>
    public static readonly string Shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "wesimracers", "shared");
    private const string Windows = "S-1-5-18", Administrators = "S-1-5-32-544";
    private static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    private readonly string _own = app.Folders.Own;
    private Sharing? _now;

    public IReadOnlyList<WindowsUser> OtherUsers => field ??= Program.IsPortable || Program.IsTest ? [] : [.. FindUsers().Where(user => user.Id != Me)];

    public IReadOnlyList<WindowsUser> SharedBy => Program.IsPortable || Program.IsTest || app.Folders.Data == Shared ? [] : Others(People(Shared) ?? []);

    public bool WaitsForStart { get; private set; }

    public Sharing Now => _now ??= Look();

    public string Code => logins.Code ?? "";

    public bool WantsCode => logins.Code is null && Now.With.Count > 0 && logins.Found;

    public bool Enter(string code)
    {
        _now = null;
        return logins.Join(code);
    }

    private Sharing Look() => DataPlace.Load(_own) is { SharedFolder.Length: > 0, Leaving: false } place
        ? new Sharing([.. (People(place.SharedFolder) ?? []).Where(id => id != Me)], logins.Code is not null)
        : Sharing.Nobody;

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
            _now = null;
        }
    }

    private string Part()
    {
        var place = DataPlace.Load(_own);
        if (place.SharedFolder.Length == 0) return "";
        logins.Leave();
        // Shut out by somebody else, there is nothing left to bring home.
        if (People(place.SharedFolder) is null) place.SharedFolder = "";
        else place.Leaving = true;
        place.Save(_own);
        WaitsForStart = app.Folders.Data != _own;
        return "From the next start of wesimracers on you are on your own again. You keep everything as it is now.";
    }

    private string Join(Sharing wish)
    {
        var place = DataPlace.Load(_own);
        var shares = place is { SharedFolder.Length: > 0, Leaving: false };
        var there = Directory.Exists(Shared) ? People(Shared) : [];
        if (there is null) return "Others on this PC share a setup already, and it is closed to you. One of them can switch your name on at this place in his wesimracers.";
        if (!shares && there is [var last] && last == Me)
        {
            // Left over from an earlier time. It must not take the place of what he has now, but he may still want it.
            Directory.Move(Shared, $"{Shared} until {DateTime.Now:yyyy-MM-dd HH-mm}");
            there = [];
        }
        var added = wish.With.Except(there).Any();
        // Whoever joins does not decide about those who are there already.
        Allow(Shared, [Me, .. wish.With, .. shares ? [] : there]);
        (place.SharedFolder, place.Leaving) = (Shared, false);
        place.Save(_own);
        WaitsForStart = app.Folders.Data != Shared;
        if (wish.Logins != (logins.Code is not null)) return ShareLogins(wish.Logins);
        if (shares) return added ? "Done. They start wesimracers in their own Windows account and choose \"Shared\"." : "";
        if (!File.Exists(Path.Combine(Shared, "settings.json"))) return "From the next start of wesimracers on you share your setup. The others start wesimracers in their own Windows account and choose \"Shared\".";
        // The questions of the first start have been answered by somebody else.
        if (app.FirstStart) app.Do(new AppCommand(CommandKind.StartAgain));
        return $"From the next start of wesimracers on you use the setup of {string.Join(" and ", Others(there).Select(user => user.Name))}. Yours is kept.";
    }

    private static List<WindowsUser> Others(IEnumerable<string> people) => [.. people.Where(id => id != Me).Select(id => new WindowsUser(id, NameOf(id) ?? "")).Where(user => user.Name.Length > 0)];

    private string ShareLogins(bool on)
    {
        if (on) return $"The others type in this code once, at this place in their own wesimracers: {logins.Start()}";
        logins.Leave();
        return "Your sign-ins and keys are your own again.";
    }

    /// <summary>After everything has been brought home, or when the program is removed. The last one takes the folder with him.</summary>
    public static void Leave(string shared)
    {
        if (People(shared) is not { } people) return;
        if (people.Count == 1) Directory.Delete(shared, recursive: true);
        else Allow(shared, people.Where(id => id != Me));
    }

    // ---- people ----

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

    /// <summary>Ids of the people who may use the folder. Null when this user is not one of them, or when it does not exist.</summary>
    internal static List<string>? People(string folder)
    {
        try
        {
            var people = new List<string>();
            foreach (FileSystemAccessRule rule in new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, false, typeof(SecurityIdentifier)))
                if (rule.IdentityReference.Value is not (Windows or Administrators) and var id) people.Add(id);
            return people.Contains(Me) ? people : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lets in exactly these people, Windows itself and administrators.</summary>
    internal static void Allow(string folder, IEnumerable<string> people)
    {
        const InheritanceFlags everythingInside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var id in people.Append(Windows).Append(Administrators).Distinct())
            rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id), FileSystemRights.FullControl, everythingInside, PropagationFlags.None, AccessControlType.Allow));
        var directory = new DirectoryInfo(folder);
        if (directory.Exists)
        {
            directory.SetAccessControl(rules);
            return;
        }
        directory.Parent!.Create();
        directory.Create(rules);
    }
}
