namespace Wsr.Core.Settings;

/// <summary>Setups from shops. Whether his downloads are looked at says every Windows user for himself: <see cref="Shops.SorterBook.Wish"/>.</summary>
public sealed class ShopSettings
{
    /// <summary>Names like E_261222 instead of those of the shop.</summary>
    public bool ShortNames;
    /// <summary>What a shop has written into the notes of a setup does not go into the folder of the game.</summary>
    public bool WithoutNotes;
    /// <summary>The driver's shops, by their ids in setup-shops.txt. Home reminds him of them in every new race week.</summary>
    public List<string> Mine = [];
    /// <summary>When an add-on fetches, by the name of its folder. Missing = as the add-on itself says.</summary>
    public Dictionary<string, FetchTime> Fetch = [];
}

public sealed class FetchTime
{
    /// <summary>False = only when he asks for it.</summary>
    public bool On = true;
    public DayOfWeek Day = DayOfWeek.Tuesday;
    /// <summary>From this hour on, by the clock of the PC, or later when the PC was off.</summary>
    public int Hour = 9;
}
