using Wsr.Core.Drawing;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

/// <summary>Measured alone, for the reason that <see cref="CockpitMemoryTests"/> gives.</summary>
[Collection(Undisturbed.Name)]
public sealed class TablesMemoryTests
{
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Drawing_a_table_takes_no_memory(Sim sim)
    {
        foreach (var overlay in TablesStage.Tables)
        {
            var picture = TablesStage.Draw(overlay, TablesStage.Shared(sim), TablesTests.AllColumns(overlay));
            var (region, one, other) = (new DirtyRegion(), new DisplayList(), new DisplayList());
            Compose(other);
            var bytes = Garbage.OnceTranslated(() =>
            {
                Compose(one);
                region.Compare(other, one);
            });
            Assert.True(bytes == 0, $"{overlay.Spec.Id} takes {bytes} bytes for ten pictures.");
            Assert.True(region.IsEmpty, $"{overlay.Spec.Id} paints although nothing has changed.");

            void Compose(DisplayList list)
            {
                list.Begin(picture.Width, picture.Height, picture.Style.Background);
                overlay.Compose(TablesStage.Shared(sim), picture.Style, list);
            }
        }
    }
}
