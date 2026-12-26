using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class OldFilesTests
{
    [Fact]
    public void What_an_old_file_lacks_has_the_value_it_was_born_with()
    {
        var (classes, holes) = FileHoles.In(typeof(AppSettings).Assembly);
        Assert.True(classes > 30, $"{classes}");
        Assert.True(holes.Length == 0, string.Join('\n', holes));
    }

    /// <summary>As test 2 wrote it, before the turns of the wheel came into it.</summary>
    [Fact]
    public void A_best_lap_from_before_the_turns_is_read()
    {
        var steps = new byte[7 * 400];
        for (var i = 0; i < 400; i++) (steps[i * 7], steps[(i * 7) + 1], steps[(i * 7) + 3]) = (0x10, 0x27, 0x20);     // half a second a step
        var lap = JsonSerializer.Deserialize($"{{\"Length\":4000,\"Steps\":\"{Convert.ToBase64String(steps)}\"}}", TargetJson.Default.OwnLapDocument)!;
        Assert.Equal(("", 1), (lap.GameBuild, lap.Format));
        Assert.Equal((4000, 199.5f), (lap.Unpack()!.Length, lap.Unpack()!.Time));
    }
}
