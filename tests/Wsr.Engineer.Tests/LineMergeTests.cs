using Wsr.Engineer.Workshop;

namespace Wsr.Engineer.Tests;

/// <summary>A change of his and a newer version of the same file.</summary>
public sealed class LineMergeTests
{
    private const string Before = "one\ntwo\nthree\nfour\nfive\nsix\n";

    [Theory]
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", Before, "one\nTWO\nthree\nfour\nfive\nsix\n")]
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "one\ntwo\nthree\nfour\nFIVE\nsix\n", "one\nTWO\nthree\nfour\nFIVE\nsix\n")]
    [InlineData("zero\none\ntwo\nthree\nfour\nfive\nsix\n", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n", "zero\none\ntwo\nthree\nfour\nfive\nsix\nseven\n")]
    [InlineData("one\ntwo\nfour\nfive\nsix\n", "one\ntwo\nthree\nfour\n4.5\nfive\nsix\n", "one\ntwo\nfour\n4.5\nfive\nsix\n")]
    // Both have done the same, or the newer version has it already.
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "one\nTWO\nthree\nfour\nfive\nsix\nseven\n", "one\nTWO\nthree\nfour\nfive\nsix\nseven\n")]
    // The same line, or one beside it: nobody knows what is meant.
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "one\n2\nthree\nfour\nfive\nsix\n", null)]
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "one\ntwo\n3\nfour\nfive\nsix\n", null)]
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "one\nthree\nfour\nfive\nsix\n", null)]
    [InlineData("one\nTWO\nthree\nfour\nfive\nsix\n", "", null)]
    public void What_only_one_side_has_changed_goes_together(string mine, string theirs, string? merged)
    {
        Assert.Equal(merged, LineMerge.Of(Before, mine, theirs));
        // It does not matter who is who.
        Assert.Equal(merged, LineMerge.Of(Before, theirs, mine));
    }

    /// <summary>Changes in all places of a long file, thrown by chance: whatever is not next to each other goes together, and the result has both.</summary>
    [Fact]
    public void In_a_long_file_every_change_finds_its_place()
    {
        var chance = new Random(5);
        for (var round = 0; round < 200; round++)
        {
            var before = Enumerable.Range(0, 120).Select(line => line % 7 == 0 ? "" : $"line {line % 11}").ToList();
            var places = Enumerable.Range(0, 40).Select(static place => place * 3).OrderBy(_ => chance.Next()).Take(8).ToArray();
            var (mine, theirs, both) = (before.ToList(), before.ToList(), before.ToList());
            for (var i = 0; i < places.Length; i++)
            {
                // From the end, so that the numbers of the lines stay right.
                var place = places.OrderDescending().ElementAt(i);
                foreach (var file in new[] { i % 2 == 0 ? mine : theirs, both }) if (i % 4 < 2) file[place] = $"changed {i}"; else file.Insert(place + 1, $"new {i}");
            }
            var merged = LineMerge.Of(string.Join('\n', before), string.Join('\n', mine), string.Join('\n', theirs));
            // Equal lines everywhere can bring two changes together that are three lines apart. Then it says so, and never something wrong.
            if (merged is not null) Assert.Equal(string.Join('\n', both), merged);
        }
    }

    [Fact]
    public void A_file_beyond_all_measure_is_left_to_an_AI()
    {
        var many = Enumerable.Range(0, 6000);
        Assert.Null(LineMerge.Of(string.Join('\n', many.Select(line => $"a{line}")), string.Join('\n', many.Select(line => $"b{line}")), string.Join('\n', many.Select(line => $"c{line}"))));
    }
}
