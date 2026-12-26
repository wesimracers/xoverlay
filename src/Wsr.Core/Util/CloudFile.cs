namespace Wsr.Core.Util;

/// <summary>Files that lie only in the cloud (OneDrive and others): opening one would download hundreds of megabytes.</summary>
public static class CloudFile
{
    private const FileAttributes OnlyThere = FileAttributes.Offline | (FileAttributes)0x440000;

    public static bool IsHere(FileInfo file) => (file.Attributes & OnlyThere) == 0;
}
