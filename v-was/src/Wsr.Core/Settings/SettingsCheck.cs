using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>Whether this program keeps what another one has written. A program from his workshop that gives a setting another name would run well, and his own value would be gone without a word.</summary>
public static class SettingsCheck
{
    /// <summary>His settings as this program knows them. What an older version has left in the file nobody needs any more, and a new program does not have to keep it.</summary>
    /// <returns>Null when there are none.</returns>
    public static byte[]? AsHeHasThem(string file) => SafeFile.Read(file, SettingsStore.From) is { } read ? SettingsStore.Bytes(read) : null;

    /// <returns>The settings that would be lost or changed, as "engineer.volume": no deeper, because names of his can follow there.</returns>
    public static List<string> Lost(byte[] file)
    {
        SortedSet<string> lost = [];
        using var was = JsonDocument.Parse(file, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        using var now = JsonDocument.Parse(SettingsStore.Bytes(SettingsStore.From(file) ?? new AppSettings()));
        foreach (var part in was.RootElement.EnumerateObject())
        {
            var kept = now.RootElement.TryGetProperty(part.Name, out var same);
            if (!kept || part.Value.ValueKind != JsonValueKind.Object || same.ValueKind != JsonValueKind.Object)
            {
                if (!kept || !Holds(same, part.Value)) lost.Add(part.Name);
                continue;
            }
            foreach (var setting in part.Value.EnumerateObject())
                if (!same.TryGetProperty(setting.Name, out var value) || !Holds(value, setting.Value)) lost.Add($"{part.Name}.{setting.Name}");
        }
        return [.. lost];
    }

    /// <summary>More than before may stand there.</summary>
    private static bool Holds(JsonElement now, JsonElement was) => now.ValueKind == was.ValueKind && was.ValueKind switch
    {
        JsonValueKind.Object => was.EnumerateObject().All(member => now.TryGetProperty(member.Name, out var value) && Holds(value, member.Value)),
        JsonValueKind.Array => now.GetArrayLength() == was.GetArrayLength() && was.EnumerateArray().Zip(now.EnumerateArray()).All(static pair => Holds(pair.Second, pair.First)),
        _ => now.GetRawText() == was.GetRawText(),
    };
}
