using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OldFilesTests
{
    [Fact]
    public void What_an_old_file_lacks_has_the_value_it_was_born_with() => Assert.Empty(FileHoles.In(typeof(CallLog).Assembly).Holes);
}
