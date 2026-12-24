using System.Text.Json.Serialization;

namespace Wsr.Core.Settings;

/// <summary>Where this Windows user's data lives. A file of its own in %LocalAppData%\\wesimracers, because settings.json is inside the folder it names.</summary>
public sealed class DataPlace
{
    /// <summary>Empty = separate. Otherwise a folder that all chosen Windows users may write to.</summary>
    public string SharedFolder = "";
    /// <summary>Off: every user signs in himself. Twitch logins are never shared.</summary>
    public bool ShareLogins;
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
[JsonSerializable(typeof(DataPlace))]
public sealed partial class DataPlaceJson : JsonSerializerContext;
