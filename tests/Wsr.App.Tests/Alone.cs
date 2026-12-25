namespace Wsr.App.Tests;

/// <summary>For tests that look at the whole desktop or at the whole process: others that run beside them would open windows or use memory.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Alone
{
    public const string Name = "alone";
}
