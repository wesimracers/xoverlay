using System.Text;
using Wsr.Core.Chat;

namespace Wsr.Core.Backup;

/// <summary>The sign-in at Google. The app may see there what it has made itself, and nothing else.</summary>
public sealed partial class BackupDesk
{
    private DriveShelf? _drive;

    /// <summary>With which he has signed in the last time.</summary>
    private (string Id, string Secret)? Client => Login.Load(_world.Web, _world.Secrets, "Google", DriveShelf.Secret, GoogleSignIn.TokenAt) is { ClientSecret.Length: > 0 } login ? (login.Client, login.ClientSecret) : GoogleSignIn.Kept(_world.Secrets);

    public void SignIn(string clientFile = "") => Begin(BackupWork.SigningIn, async stop =>
    {
        var client = clientFile.Length > 0 ? ReadClient(await File.ReadAllBytesAsync(clientFile, stop).ConfigureAwait(false)) : Client ?? _world.GoogleClient;
        if (client is not var (id, secret)) throw new BackupException("This is not the file of a Google client of the type \"Desktop app\", and not your page about the backup. Please choose the one you have just downloaded.", needsHim: true);
        var answer = await GoogleSignIn.RunAsync(_world.Web, id, secret, DriveShelf.Rights, (link, _) =>
        {
            Update(view => view with { SignInLink = link });
            _world.OpenLink(link);
        }, _world.Time, stop).ConfigureAwait(false);
        // Google lets people take rights away on the way.
        if (answer.Text("scope") is { Length: > 0 } given && !given.Split(' ').Contains(DriveShelf.Rights)) throw new BackupException("Google was not allowed to let the app keep files there. Please sign in again and leave that tick on.", needsHim: true);
        Login.Store(_world.Secrets, DriveShelf.Secret, answer, id, secret, DriveShelf.Rights);
        KeepClient();
        _drive = null;
        lock (_gate) if (_book.To != BackupTo.GoogleDrive) Choose(BackupTo.GoogleDrive);
    });

    /// <summary>His own client goes along with his keys. The one that the app brings along is in every copy of it.</summary>
    private void KeepClient()
    {
        if (Client is { } his && his.Id != _world.GoogleClient?.Id) GoogleSignIn.Keep(_world.Secrets, his.Id, his.Secret);
    }

    private static (string Id, string Secret)? ReadClient(byte[] file) => GoogleSignIn.ReadFile(file) ?? BackupSheet.ClientIn(Encoding.UTF8.GetString(file));

    /// <summary>On this PC. What is kept there stays, and his other PCs stay signed in.</summary>
    public void SignOut()
    {
        _world.Secrets.Write(DriveShelf.Secret, null);
        _drive = null;
        Show();
    }

    private IBackupShelf Shelf()
    {
        switch (_book.To)
        {
            case BackupTo.Folder when _book.Folder.Length > 0: return _world.InFolder(_book.Folder, _world.Time);
            case BackupTo.GoogleDrive:
                if (_drive is null && Login.Load(_world.Web, _world.Secrets, "Google", DriveShelf.Secret, GoogleSignIn.TokenAt) is { } login) _drive = new DriveShelf(login, _world.Time);
                return _drive ?? throw new BackupException("Sign in at Google first.", needsHim: true);
            default: throw new BackupException("Choose first where your backups shall go.", needsHim: true);
        }
    }
}
