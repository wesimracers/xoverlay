namespace Wsr.Core.Settings;

/// <summary>Setups from shops: downloads that find their folder, and add-ons that fetch them.</summary>
public sealed class ShopSettings
{
    /// <summary>Put setups from the Windows folder "Downloads" where they belong. Null = he is asked when the first one arrives.</summary>
    public bool? SortDownloads;
    /// <summary>Names like E_261222 instead of those of the shop.</summary>
    public bool ShortNames;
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
