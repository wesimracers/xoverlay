namespace Wsr.App.Tests;

/// <summary>
/// For tests beside which no other may run: there is only one desktop, one keyboard and one clipboard, some measure memory or how
/// quickly something comes, and whole races take megabytes and a processor.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Alone
{
    public const string Name = "alone";
}
