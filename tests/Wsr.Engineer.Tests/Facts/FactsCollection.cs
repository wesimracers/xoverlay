namespace Wsr.Engineer.Tests.FactTests;

/// <summary>Whole races and thousands of sentences keep every processor busy. They run after the tests that wait for a real clock, or those would miss their moment.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FactsCollection
{
    public const string Name = "facts";
}
