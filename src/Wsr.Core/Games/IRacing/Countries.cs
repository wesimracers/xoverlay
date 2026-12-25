namespace Wsr.Core.Games.IRacing;

/// <summary>iRacing gives every country a number, nearly in alphabetical order. Two letters (ISO 3166) for each number from 1 on, blank where it is no country.</summary>
internal static class Countries
{
    private const string Codes =
        "    AFAXALDZASADAOAIAQAGARAMAWAUATAZBSBHBDBBBEBZBJBMBTBOBABWBRVGBNBGBFBIKHCMCACVKYCFTDCLCNCXCCCOKMCKCRHRCYCZCDDKDJDMDOECEGSVGQEREEETFKFOFJFIFRGFPFGAGM"
        + "GEDEGHGIGRGLGDGPGUGTGGGNGWGYHTHNHKHUISINIDIQIEIMILITCIJMJPJEJOKZKEKIKWKGLALVLBLSLRLYLILTLUMOMKMGMWMYMVMLMTMHMQMRMUYTMXFMMDMCMNMEMSMAMZNANRNPNL  NCNZNI"
        + "NENGNUNFMPNOOMPKPWPSPAPGPYPEPHPNPLPTPRQACGRERORWSHKNLCPMVCBLMFWSSMSTSASNRSSCSLSGSKSISBSOZAGSKRESLKSRSJSZSECHTWTJTZTHTLTGTKTOTTTNTRTMTCTVUGUAAEGBUSUYUZ"
        + "VUVAVEVNVIWFEHYEZMZWGBGBGBGBBQCWSXSY";

    /// <summary>Empty when there is no country of this number.</summary>
    public static string Code(int number) => number > 0 && number * 2 <= Codes.Length ? Codes.Substring((number - 1) * 2, 2).Trim() : "";
}
