using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Tests.Words;

/// <summary>Made-up race pictures with everything a driver asks about, and the sentences in the text files next to this one.</summary>
internal static class Picture
{
    public static IEnumerable<string[]> Lines(string file)
    {
        using var reader = new StreamReader(typeof(Picture).Assembly.GetManifestResourceStream("words." + file)!);
        while (reader.ReadLine() is { } line) if (line.Length > 0 && line[0] != '#') yield return line.Split('|', StringSplitOptions.TrimEntries);
    }

    /// <summary>Lap 62 of a long race, P4. Moreau is 3.8 ahead and coming back, Ruiz 6.1 behind and dropping away.</summary>
    public static FactSheet Fixed(bool metric = true) => new FactSheet(new Units(metric, metric), true)
        .Block("session").Word("phase", "green").Word("flag", "none").Add("lap", 62, FactKind.LapNumber).Add("to_go", 34.6f, FactKind.Laps, 1, Trust.Estimated)
            .Add("total", 97, FactKind.Laps, 0, Trust.Estimated).Add("left", 3192, FactKind.Minutes, 1)
        .Block("me").Word("car", "27").Word("class", "GTP").Add("place", 4, FactKind.Place).Add("class_cars", 16, FactKind.Count).Add("place_all", 7, FactKind.Place)
            .Add("net_place", 3, FactKind.Place, 0, Trust.Estimated).Add("gained", 2, FactKind.Places)
            .Where("where", new Place(PlaceKind.Turn, 7, "", 0.4f)).Add("last_lap_time", 95.1f, FactKind.LapTime).Add("best_lap_time", 93.8f, FactKind.LapTime)
            .Add("pace_lap_time", 95, FactKind.LapTime).Word("pace_trend", "steady").Add("stint", 22, FactKind.Laps).Add("stops", 1, FactKind.Count)
        .Block("ahead").Word("car", "8").Name("name", "A. Moreau").Add("gap", 3.8f, FactKind.Seconds, 1).Word("gap_trend", "closing").Add("gap_change", 0.24f, FactKind.SecondsPerLap, 1)
            .Word("faster", "me").Add("faster_by", 0.21f, FactKind.SecondsPerLap, 1).Add("last_lap_time", 95.4f, FactKind.LapTime)
            .Add("stint", 24, FactKind.Laps).Add("stops", 1, FactKind.Count).Word("tyre", "dry").Word("pits", "no")
        .Block("behind").Word("car", "41").Name("name", "J. Ruiz").Add("gap", 6.1f, FactKind.Seconds, 1).Word("gap_trend", "growing").Add("gap_change", 0.1f, FactKind.SecondsPerLap, 1)
            .Word("faster", "me").Add("faster_by", 0.1f, FactKind.SecondsPerLap, 1).Add("last_lap_time", 95.3f, FactKind.LapTime)
            .Add("stint", 9, FactKind.Laps).Add("stops", 2, FactKind.Count).Word("tyre", "dry").Word("pits", "no")
        .Block("leader").Word("car", "3").Name("name", "K. Weber").Add("gap", 21.7f, FactKind.Seconds, 1)
        .Block("road_ahead").Word("car", "116").Word("class", "GT3").Word("role", "slower_class").Add("gap", 2.4f, FactKind.Seconds, 1)
        .Block("road_behind").Word("car", "18").Word("class", "LMP2").Word("role", "slower_class").Add("gap", 4, FactKind.Seconds, 1)
        .Block("fuel").Add("left", 31.4f, FactKind.Litres, 1).Add("tank", 89, FactKind.Litres).Add("use", 2.71f, FactKind.LitresPerLap, 2).Add("left", 11.5f, FactKind.Laps, 1)
            .Add("short", 23.1f, FactKind.Laps, 1).Add("add", 63, FactKind.Litres)
        .Block("tyres").Word("kind", "dry").Add("used", 22, FactKind.Laps).Add("lf_tread", 0.71f, FactKind.Share, 0, Trust.Old, 2094)
            .Add("rf_tread", 0.78f, FactKind.Share, 0, Trust.Old, 2094).Add("lr_tread", 0.74f, FactKind.Share, 0, Trust.Old, 2094)
            .Add("rr_tread", 0.8f, FactKind.Share, 0, Trust.Old, 2094)
            .Add("good_for", 14, FactKind.Laps, 0, Trust.Estimated)
        .Block("stop").Word("call", "stay_out").Add("stops_left", 1, FactKind.Count, 0, Trust.Estimated).Add("on_lap", 71, FactKind.LapNumber, 0, Trust.Estimated).Add("in", 9, FactKind.Laps, 0, Trust.Estimated)
            .Add("from_lap", 68, FactKind.LapNumber, 0, Trust.Estimated).Add("to_lap", 73, FactKind.LapNumber, 0, Trust.Estimated)
            .Add("loss", 41, FactKind.Seconds, 0, Trust.Estimated).Add("now_place", 8, FactKind.Place, 0, Trust.Estimated).Word("now_ahead_car", "19")
            .Add("now_ahead_gap", 2.9f, FactKind.Seconds, 1, Trust.Estimated).Word("now_behind_car", "77").Add("now_behind_gap", 5.2f, FactKind.Seconds, 1, Trust.Estimated)
        .Block("weather").Word("track", "dry").Word("trend", "steady").Word("rain", "no").Add("air", 20, FactKind.Celsius).Add("track", 27, FactKind.Celsius)
            .Add("wind", 3.9f, FactKind.Speed)
        .Block("limits").Add("points", 9, FactKind.Points).Add("limit", 25, FactKind.Points).Add("left_points", 16, FactKind.Points)
        .Block("damage").Add("body", float.NaN, FactKind.Percent);

    /// <summary>The same with other values each time.</summary>
    /// <param name="needs">Words the sentence relies on, "ahead.gap_trend" is "closing".</param>
    public static FactSheet Random(Random random, IReadOnlyDictionary<string, string> needs)
    {
        var place = Whole(2, 14);
        var lap = Part(85, 125);
        var points = Whole(1, 20);
        var (now, stop) = (Whole(20, 60), Whole(66, 72));
        var (ahead, behind) = (Word("ahead.gap_trend", "closing", "growing", "steady"), Word("behind.gap_trend", "closing", "growing", "steady"));
        var sheet = new FactSheet(new Units(true, true), true)
            .Block("session").Word("phase", "green").Add("lap", now, FactKind.LapNumber).Add("to_go", Part(2, 60), FactKind.Laps, 1, Trust.Estimated)
                .Add("total", Whole(61, 120), FactKind.Laps, 0, Trust.Estimated).Add("left", Whole(10, 170) * 60, FactKind.Minutes, 1)
            .Block("me").Word("car", "27").Outside("class", "GTP", 9).Add("place", place, FactKind.Place).Add("class_cars", 26, FactKind.Count)
                .Add("place_all", place + Whole(1, 9), FactKind.Place).Add("net_place", Math.Max(1, place - Whole(1, 3)), FactKind.Place, 0, Trust.Estimated)
                .Add("gained", Whole(1, 6), FactKind.Places)
                .Where("where", new Place(PlaceKind.Turn, 7, "", 0.4f)).Add("last_lap_time", Part(lap, lap + 1.5f), FactKind.LapTime)
                .Add("best_lap_time", Part(lap - 1.5f, lap - 0.3f), FactKind.LapTime).Add("pace_lap_time", Part(lap + 0.2f, lap + 0.9f), FactKind.LapTime).Word("pace_trend", "steady")
                .Add("stint", Whole(1, 30), FactKind.Laps).Add("stops", Whole(1, 3), FactKind.Count)
            .Block("ahead").Word("car", "8").Name("name", "A. Moreau").Add("gap", Part(0.3f, 14), FactKind.Seconds, 1).Word("gap_trend", ahead)
                .Add("gap_change", Part(0.1f, 0.9f), FactKind.SecondsPerLap, 1).Word("faster", Word("ahead.faster", ahead == "closing" ? "me" : ahead == "growing" ? "him" : "equal"))
                .Add("faster_by", Part(0.1f, 0.9f), FactKind.SecondsPerLap, 1).Add("last_lap_time", Part(lap - 0.5f, lap + 2), FactKind.LapTime)
                .Add("stint", Whole(1, 30), FactKind.Laps).Add("stops", Whole(1, 4), FactKind.Count).Word("tyre", "dry").Word("pits", "no")
            .Block("behind").Word("car", "41").Name("name", "J. Ruiz").Add("gap", Part(0.3f, 14), FactKind.Seconds, 1).Word("gap_trend", behind)
                .Add("gap_change", Part(0.1f, 0.9f), FactKind.SecondsPerLap, 1).Word("faster", Word("behind.faster", behind == "closing" ? "him" : behind == "growing" ? "me" : "equal"))
                .Add("faster_by", Part(0.1f, 0.9f), FactKind.SecondsPerLap, 1).Add("last_lap_time", Part(lap - 0.5f, lap + 2), FactKind.LapTime)
                .Add("stint", Whole(1, 30), FactKind.Laps).Add("stops", Whole(1, 4), FactKind.Count).Word("tyre", "dry").Word("pits", "no")
            .Block("leader").Word("car", "3").Name("name", "K. Weber").Add("gap", Part(15, 70), FactKind.Seconds, 1)
            .Block("road_ahead").Word("car", "116").Outside("class", "GT3", 9).Add("gap", Part(0.5f, 8), FactKind.Seconds, 1)
            .Block("road_behind").Word("car", "18").Outside("class", "LMP2", 9).Add("gap", Part(0.5f, 8), FactKind.Seconds, 1)
            .Block("fuel").Add("left", Part(8, 80), FactKind.Litres, 1).Add("tank", 89, FactKind.Litres).Add("use", Part(2, 4, 2), FactKind.LitresPerLap, 2)
                .Add("left", Part(1.5f, 28), FactKind.Laps, 1).Add("short", Part(0.6f, 30), FactKind.Laps, 1).Add("add", Whole(5, 88), FactKind.Litres)
            .Block("tyres").Word("kind", "dry").Add("used", Whole(1, 40), FactKind.Laps).Add("lf_tread", Part(0.4f, 0.99f, 2), FactKind.Share, 0, Trust.Old, 2094)
                .Add("rf_tread", Part(0.4f, 0.99f, 2), FactKind.Share, 0, Trust.Old, 2094).Add("lr_tread", Part(0.4f, 0.99f, 2), FactKind.Share, 0, Trust.Old, 2094)
                .Add("rr_tread", Part(0.4f, 0.99f, 2), FactKind.Share, 0, Trust.Old, 2094).Add("good_for", Whole(2, 30), FactKind.Laps, 0, Trust.Estimated)
            .Block("stop").Word("call", Word("stop.call", "stay_out")).Add("stops_left", Whole(1, 4), FactKind.Count, 0, Trust.Estimated)
                .Add("on_lap", stop, FactKind.LapNumber, 0, Trust.Estimated).Add("in", stop - now, FactKind.Laps, 0, Trust.Estimated).Add("from_lap", Whole(61, 65), FactKind.LapNumber, 0, Trust.Estimated)
                .Add("to_lap", Whole(73, 80), FactKind.LapNumber, 0, Trust.Estimated).Add("loss", Whole(28, 62), FactKind.Seconds, 0, Trust.Estimated)
                .Add("now_place", place + Whole(1, 9), FactKind.Place, 0, Trust.Estimated)
                .Word("now_ahead_car", "19").Add("now_ahead_gap", Part(0.4f, 9), FactKind.Seconds, 1, Trust.Estimated).Word("now_behind_car", "77")
                .Add("now_behind_gap", Part(0.4f, 9), FactKind.Seconds, 1, Trust.Estimated)
            .Block("weather").Word("track", Word("weather.track", "dry", "lightly wet")).Word("trend", Word("weather.trend", "steady", "drying"))
                .Word("rain", Word("weather.rain", "no")).Add("air", Whole(5, 38), FactKind.Celsius).Add("track", Whole(8, 55), FactKind.Celsius).Add("wind", 3.9f, FactKind.Speed)
            .Block("limits").Add("points", points, FactKind.Points).Add("limit_points", 25, FactKind.Points).Add("left_points", 25 - points, FactKind.Points)
            .Block("corner").Where("where", new Place(PlaceKind.Turn, 5, "", 0.3f)).Add("lost", Part(0.1f, 1.4f), FactKind.Seconds, 1);
        // Few games have a forecast, and "no rain on the way" is true only with it. "Fuel only" is true only when the plan keeps the tyres.
        if (needs.TryGetValue("weather.forecast", out var forecast)) sheet.Block("weather").Word("forecast", forecast);
        if (needs.TryGetValue("stop.tyres", out var tyres)) sheet.Block("stop").Word("tyres", tyres);
        return sheet;

        float Part(float from, float to, int decimals = 1) => MathF.Round(from + ((float)random.NextDouble() * (to - from)), decimals);
        int Whole(int from, int to) => random.Next(from, to + 1);
        string Word(string path, params string[] options) => needs.TryGetValue(path, out var need) ? need : options[random.Next(options.Length)];
    }
}
