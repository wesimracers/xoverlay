using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InputForge.Core;

public sealed record ConfigLoadResult(AppConfig Config, string? Warning);

/// <summary>Loads/saves config.json atomically with a .bak copy. Never throws on bad content.</summary>
public sealed class ConfigStore
{
    public const string FileName = "config.json";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, FileName);

    public ConfigStore(string directory)
    {
        Directory = directory;
    }

    public ConfigLoadResult Load()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (!File.Exists(FilePath))
            {
                var starter = Presets.CreateStarterConfig();
                TrySave(starter, out _);
                return new ConfigLoadResult(starter, null);
            }
            var json = File.ReadAllText(FilePath);
            var cfg = Deserialize(json);
            return new ConfigLoadResult(cfg, null);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            string? backup = PreserveCorrupt();
            var starter = Presets.CreateStarterConfig();
            return new ConfigLoadResult(starter,
                $"config.json could not be read ({ex.Message}). Started with a fresh config." +
                (backup is null ? "" : $" The old file was kept as {Path.GetFileName(backup)}."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ConfigLoadResult(Presets.CreateStarterConfig(), $"config.json could not be opened ({ex.Message}). Changes may not be saved.");
        }
    }

    public static AppConfig Deserialize(string json)
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? throw new JsonException("File is empty.");
        cfg.Normalize();
        return cfg;
    }

    public static string Serialize(AppConfig config) => JsonSerializer.Serialize(config, JsonOptions);

    /// <summary>Writes to a temp file then swaps it in, keeping the previous file as config.json.bak.</summary>
    public bool TrySave(AppConfig config, out string? error)
    {
        error = null;
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var json = Serialize(config);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(FilePath))
                File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else
                File.Move(tmp, FilePath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private string? PreserveCorrupt()
    {
        try
        {
            var dest = Path.Combine(Directory, "config.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
            File.Copy(FilePath, dest, overwrite: true);
            return dest;
        }
        catch
        {
            return null;
        }
    }
}
