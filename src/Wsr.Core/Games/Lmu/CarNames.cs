using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// Which car an entry drives. LMU's recordings only name the entry, "Iron Dames 2025 #85:LM"; while the game runs it names the
/// car as well. So every entry that was on track once is remembered, for the evenings on which only the recordings are there.
/// </summary>
public sealed class CarNames
{
    private static readonly KnowledgeKey Key = new("entries", Sim.LeMansUltimate);
    private readonly IKnowledge _knowledge;
    private readonly ConcurrentDictionary<string, string> _cars;
    private volatile bool _isNew;

    public CarNames(IKnowledge knowledge)
    {
        _knowledge = knowledge;
        _cars = new(knowledge.Load(Key, CarNamesJson.Default.CarNamesDocument)?.Cars ?? []);
    }

    /// <summary>Null when it was never on track here. Any thread.</summary>
    public string? Of(string entry) => _cars.GetValueOrDefault(entry);

    /// <summary>On the race thread.</summary>
    internal void Learn(string entry, string car)
    {
        if (entry.Length == 0 || car.Length == 0 || (_cars.TryGetValue(entry, out var known) && known == car)) return;
        (_cars[entry], _isNew) = (car, true);
    }

    /// <summary>The game has closed.</summary>
    internal void Keep(string gameBuild)
    {
        if (!_isNew) return;
        _isNew = false;
        _knowledge.Save(Key, new CarNamesDocument { GameBuild = gameBuild, SavedAt = DateTimeOffset.UtcNow, Cars = new(_cars) }, CarNamesJson.Default.CarNamesDocument);
    }
}

internal sealed record CarNamesDocument : KnowledgeDocument
{
    public Dictionary<string, string> Cars { get; init; } = [];
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(CarNamesDocument))]
internal sealed partial class CarNamesJson : JsonSerializerContext;
