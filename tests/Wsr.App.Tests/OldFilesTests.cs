using Wsr.App.Host;
using Wsr.Tests;

namespace Wsr.App.Tests;

public sealed class OldFilesTests
{
    [Fact]
    public void What_an_old_file_lacks_has_the_value_it_was_born_with() => Assert.Empty(FileHoles.In(typeof(AppHost).Assembly).Holes);
}
