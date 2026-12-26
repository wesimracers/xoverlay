using System.Text;
using Wsr.Core.Settings;
using Wsr.Core.Shops;

namespace Wsr.Tests;

/// <summary>
/// Sixty invented downloads as they come from the shops in one evening: names of every kind, zips, files that say nothing,
/// broken ones and hostile ones. Each one with the places where it belongs; none = the driver has to be asked, or it is nothing.
/// </summary>
internal static class ShopEvening
{
    public sealed record Item(string Name, byte[] Content, string Page, string[] Places);

    private const string Gng = "https://app.grid-and-go.com/x", Cda = "https://coachdaveacademy.com/x", P1Doks = "https://p1doks.com/x", Friend = "https://chat.example.com/x";

    /// <summary>In the order of their arrival. The number is the setup in it, so all are different.</summary>
    public static IReadOnlyList<Item> Items { get; } =
    [
        // By the name alone.
        One("VRS_26S4AB_NSXGT3_Monza_R1_112L.sto", ShopStage.Vrs, "acuransxevo22gt3/MON"),
        One("VRS_26S4CD_M4GT3_Suzuka_GTSprint_R1_Full.sto", ShopStage.Vrs, "bmwm4gt3/SUZ"),
        One("VRS_Porsche_911_GT3_R_Monza_Q.sto", ShopStage.Vrs, "porsche992rgt3/MON"),
        One("VRS_26S4AB_992GT3R_NECw9_Q_1Lap.sto", ShopStage.Vrs, "porsche992rgt3/NORD"),
        One("VRS_263_AB_296GT3_Interlagos_Q1.sto", ShopStage.Unknown, "ferrari296gt3/INT"),
        One("VRS_26S4AB_FordGT3_RoadAtlanta_R1_Wet.sto", ShopStage.Unknown, "fordmustanggt3/ATL"),
        One("GO 26S1 IMSA 720S GT3 Daytona R Esport Alternative.sto", ShopStage.Go, "mclaren720sgt3/DAY"),
        One("GO 26S2 GTS 296GT3 Spa Q Safe.sto", ShopStage.Go, "ferrari296gt3/SPA"),
        One("GO 26S3 Suzuka 1000km 296GT3 Suzuka Q Esport.sto", ShopStage.Unknown, "ferrari296gt3/SUZ"),
        One("24S4 IMSA M4GT3 RBR E01.sto", Cda, "bmwm4gt3/RBR"),
        One("CDA 26S3 GT3E 296GT3 ROA E01.sto", ShopStage.Unknown, "ferrari296gt3/ATL"),
        One("CDA 26S3 SUZ1000 296GT3 SUZ E01.sto", Cda, "ferrari296gt3/SUZ"),
        One("26S4-W01-GnG-Oulten-Caterham420R-Q-Safe.sto", Gng, "caterham caterham420r/OUT"),
        One("26S4-W02-GnG-Creventic-Barca-M4 GT4-Q-Wet.sto", Gng, "bmwm4evogt4/BARC"),
        One("26S2-GnG-NBR24h-M4 GT4-Nuerburgring-Q-1L.sto", Gng, "bmwm4evogt4/NORD"),
        One("HYMO_26S4_GTE_C8_Nords_cQ.sto", ShopStage.Unknown, "c8rvettegte/NORD"),
        One("HYMO_IR18_26S4_Texas_CQ.sto", ShopStage.Unknown, "dallarair18/TEX"),
        One("P1Doks_296GT3_Suzuka_GTS_Q_26S3W12.sto", P1Doks, "ferrari296gt3/SUZ"),
        One("P1Doks_Cup9922_Bathurst_PorscheCup_Esafe_26S3W4.sto", P1Doks, "porsche9922cup/BAT"),
        One("ARA_26S3_FORDGT3_NECW6_Q1_RT.sto", ShopStage.Unknown, "fordmustanggt3/NORD"),
        One("SRS_26S4_BMW M4 GT3_Red Bull Ring_E2.sto", ShopStage.Unknown, "bmwm4gt3/RBR"),
        One("BMW M4 GT3 EVO - Nürburgring GP (wet).sto", Friend, "bmwm4gt3/NURB"),
        One("MERCEDES-AMG GT3 EVO at Circuit de Spa-Francorchamps.sto", Friend, "mercedesamgevogt3/SPA"),
        One("ferrari 296 challenge silverstone race.sto", Friend, "ferrari296challenge/SIL"),

        // Lap files say it themselves, whatever they are called and wherever he has kept them until now.
        new("100001_lamborghinitemerariogt3.blap", ShopStage.Lap("lamborghinitemerariogt3", @"roadamerica\full"), ShopStage.Unknown, ["lamborghinitemerariogt3/ROA/100001_lamborghinitemerariogt3.blap"]),
        new("Monza best.blap", ShopStage.Lap("bmwm4gt3", @"spa\2024\up"), Friend, ["bmwm4gt3/SPA/Monza best.blap"]),
        new("optimal.olap", ShopStage.Lap(@"stockcars\toyotacamry2022", @"daytona\2011\road", isOptimal: true), Friend, ["stockcars toyotacamry2022/DAY/optimal.olap"]),
        new("new track.blap", ShopStage.Lap("ferrari296gt3", @"kyalami\gp"), Friend, ["ferrari296gt3/KYA/new track.blap"]),

        // Le Mans Ultimate: the car stands in the file, the track in the name.
        new("GO3 720S LMGT3 COTAntl W R02.svm", ShopStage.Svm("McLaren_720S_LMGT3_Evo", 2), ShopStage.Go, ["LMU/Circuit Of The Americas/GO3 720S LMGT3 COTAntl W R02.svm"]),
        new("GO4 720S LMGT3 MON ENDU R01_S02.svm", ShopStage.Svm("McLaren_720S_LMGT3_Evo", 3), ShopStage.Unknown, ["LMU/Monza/GO4 720S LMGT3 MON ENDU R01_S02.svm"]),
        new("CDA 296 SIL Quali Safe.svm", ShopStage.Svm("Ferrari_296_LMGT3", 4), Cda, ["LMU/Silverstone/CDA 296 SIL Quali Safe.svm"]),
        new("Jlopez_R_Le Mans_V2_296_GT3.svm", ShopStage.Svm("Ferrari_296_LMGT3", 5), ShopStage.Unknown, ["LMU/Lemans/Jlopez_R_Le Mans_V2_296_GT3.svm"]),
        new("GO3 963 LMDh BRN E Q01.svm", ShopStage.Svm("Porsche_963", 6), ShopStage.Go, []),                          // LMU has made no folder for Bahrain yet
        new("my best.svm", ShopStage.Svm("Ferrari_296_LMGT3", 7), Friend, []),

        // Zips: the folders in it, its own name, or a lap file beside the others.
        new("weekly pack.zip", ShopStage.Zip(("iRacing/setups/bmwm4gt3/Spa/R1.sto", Setup("zip 1")), ("iRacing/setups/bmwm4gt3/Spa/wet/R1 Wet.sto", Setup("zip 2")), ("iRacing/setups/readme.txt", [65])), Friend, ["bmwm4gt3/SPA/R1.sto", "bmwm4gt3/SPA/R1 Wet.sto"]),
        new("25S1W08-GnG-296GT3-Hungaroring.zip", ShopStage.Zip(("Q.sto", Setup("zip 3")), ("R.sto", Setup("zip 4"))), Gng, ["ferrari296gt3/HUN/Q.sto", "ferrari296gt3/HUN/R.sto"]),
        new("data pack.zip", ShopStage.Zip(("R1.sto", Setup("zip 5")), ("ghost/77.blap", ShopStage.Lap("porsche992rgt3", @"suzuka\grandprix"))), ShopStage.Unknown, ["porsche992rgt3/SUZ/R1.sto", "porsche992rgt3/SUZ/77.blap"]),
        new("two cars.zip", ShopStage.Zip(("bmwm4gt3/Fuji/Q.sto", Setup("zip 6")), ("ferrari296gt3/Fuji/Q.sto", Setup("zip 7"))), Friend, ["bmwm4gt3/FUJ/Q.sto", "ferrari296gt3/FUJ/Q.sto"]),
        new("BMW M4 GT3 Sebring evil.zip", ShopStage.Zip(("../../../../evil.sto", Setup("zip 8")), (@"..\..\C:\Windows\con.sto", Setup("zip 9")), ("run.exe", [77, 90]), ("setup.sto.exe", [77, 90])), Friend, ["bmwm4gt3/SEB/evil.sto", "bmwm4gt3/SEB/_con.sto"]),
        new("BMW M4 GT3 Imola bomb.zip", ShopStage.Zip(("bomb.sto", new byte[30 << 20]), ("small.sto", Setup("zip 10"))), Friend, ["bmwm4gt3/IMO/small.sto"]),
        new("holiday.zip", ShopStage.Zip(("beach.jpg", [1, 2, 3])), Friend, []),
        new("broken.zip", [80, 75, 3, 4, 1, 2, 3], Friend, []),

        // Not certain, so he is asked.
        One("Q.sto", ShopStage.Vrs), One("race.sto", Friend), One("Fixed.sto", ShopStage.Unknown),
        One("VRS_26S4AB_LGT3_Monza_R1_Full.sto", ShopStage.Vrs), One("GO 26S1 IMSA 992GT3 MONZA E R.sto", ShopStage.Go), One("25S1W08-GnG-PCUP-Sebring-RaceSAFE.sto", Gng),
        One("26S3-W12-GnG-LeMans-Ferrari-Q.sto", Gng), One("26S3-GnG-DTM-Q.sto", Gng), One("HYMO_GTS_26S2_F296_CQ.sto", ShopStage.Unknown), One("HYMO_NEC6_26S2_M4_CQ.sto", ShopStage.Unknown),
        One("296GT3 ROA E01.sto", Friend), One("VRS_296GT3_Spa_or_Monza_R.sto", ShopStage.Unknown), One("GO 26S1 NextGen BristolDirt R Looser.sto", ShopStage.Go), One("P1Doks_BMWGT4_Lonng_Beech_Q.sto", P1Doks),

        // No setups at all, whatever they are called.
        new("VRS_296GT3_Monza_R1.sto", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Please sign in to download this setup. It is only for subscribers.</body></html>"), ShopStage.Vrs, []),
        new("VRS_296GT3_Monza_Q1.sto", Setup("half")[..1200], ShopStage.Vrs, []),
        new("nothing.blap", ShopStage.Lap("ferrari296gt3", @"monza\full")[..40_000], Friend, []),
        new("VRS_296GT3_Monza_R2.sto.crdownload", Setup("unfinished"), ShopStage.Vrs, []),
    ];

    /// <summary>An invented Windows user in a folder, with all of them in his downloads: start the app with --data and this folder, and it has something to sort.</summary>
    /// <param name="folder">An empty one.</param>
    public static void Prepare(string folder)
    {
        var stage = new ShopStage(Path.GetFullPath(folder));
        foreach (var item in Items) stage.Download(item.Name, item.Content, item.Page);
        Directory.Delete(stage.Own, recursive: true);
        var settings = new SettingsStore(folder);
        (settings.Master.General.FirstRunDone, settings.Master.Shops) = (true, new ShopSettings { Mine = ["vrs", "go"] });
        settings.Commit();
        settings.Flush();
        // Otherwise all of it is old.
        new SorterBook { Wish = SortWish.Yes, Seen = [], SeenIn = stage.Downloads }.Save(folder);
    }

    private static Item One(string name, string page, string folder = "") => new(name, Setup(name), page, folder.Length > 0 ? [$"{folder}/{name}"] : []);

    /// <summary>Another one for every name.</summary>
    private static byte[] Setup(string name) => ShopStage.Sto(name.Sum(letter => letter * 31) + (name.Length * 7919));
}
