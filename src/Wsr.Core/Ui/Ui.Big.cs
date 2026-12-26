using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

public sealed partial class Ui
{
    /// <summary>A size of its own, for the one thing on a page that must be readable from the seat.</summary>
    public SizedFont Big(float size) => _fonts.Get(BuiltInFonts.Family, 600, Px(size));
}
