using Wsr.Core.Knowledge;

namespace Wsr.Engineer.Handbook;

/// <summary>
/// What a race engineer looks for, what he knows about cars, setups and driving, and how he works: ai/AGENTS.md, built into the program and part of the rules of every talk. A model knows most of it from
/// somewhere, but not which of two answers is right in a simulator, and not in which order to think. The driver can change it, see <see cref="AiBook"/>.
/// </summary>
internal static class EngineerHandbook
{
    /// <summary>As the brain gets it when the driver has changed nothing. The same in every talk, so that the services can keep it.</summary>
    public static string Text { get; } = AiBook.ForTheAi(AiBook.Original);
}
