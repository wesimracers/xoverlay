using System.Text;
using System.Text.Json;
using Wsr.Core.Setup;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Garage;

/// <summary>
/// What is known about his car in general, for a brain: what can be set on it, which way the numbers go, and what that does. All of it are our own facts, nothing is of
/// his setup, so it may go to an AI beside a restricted one too. It says nothing about this race, so nobody checks his words by it.
/// </summary>
internal static class CarSheet
{
    private static readonly string[] Columns = ["setting", "higher_number_is", "it_makes_entry", "it_makes_middle", "it_makes_exit", "step_or_choices", "from", "to", "turned", "what_it_does"];

    /// <returns>One object in JSON.</returns>
    public static string Of(CarFacts car) => Encoding.UTF8.GetString(AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteStartObject("car_sheet");
        json.WriteString("car", car.Name);
        if (car.Class.Length > 0) json.WriteString("class", car.Class);
        json.WriteBoolean("has_abs", car.HasAbs);
        if (car.RideHeight is { } height) Height(json, height);
        if (car.Wing is { } wing) Wing(json, wing);
        if (car.TestOrder.Count > 0) json.WriteString("order_worth_testing", string.Join(", ", car.TestOrder.Where(id => car.Settings.Any(setting => setting.Id == id)).Select(Plain)));
        if (car.ManualOrder.Count > 0) json.WriteString("order_of_its_manual", string.Join(", ", car.ManualOrder.Select(Plain)));
        if (car.Notes.Count > 0) json.WriteString("notes", string.Join(" ", car.Notes));
        json.WriteStartArray("columns");
        foreach (var column in Columns) json.WriteStringValue(column);
        json.WriteEndArray();
        json.WriteStartArray("rows");
        foreach (var setting in car.Settings.OrderBy(setting => Place(car.TestOrder, setting.Id))) Row(json, car, setting);
        json.WriteEndArray();
        json.WriteEndObject();
        json.WriteEndObject();
    }).Span);

    private static void Row(Utf8JsonWriter json, CarFacts car, SettingFacts setting)
    {
        json.WriteStartArray();
        json.WriteStringValue(Plain(setting.Id));
        json.WriteStringValue(setting.Amount switch { Direction.HigherIsMore => "more", Direction.HigherIsLess => "less", _ => "not known" });
        foreach (var effect in (ReadOnlySpan<Direction>)[setting.MoreOversteer.Entry, setting.MoreOversteer.Middle, setting.MoreOversteer.Exit])
            if (effect == Direction.Unknown) json.WriteNullValue();
            else json.WriteStringValue(effect == Direction.HigherIsMore ? "oversteer" : "understeer");
        if (setting.Choices.Count > 0)
        {
            json.WriteStringValue(string.Join(" ", setting.Choices));
            json.WriteNullValue();
            json.WriteNullValue();
        }
        else foreach (var number in (ReadOnlySpan<float>)[setting.Step, setting.Min, setting.Max])
            if (float.IsNaN(number)) json.WriteNullValue();
            else json.WriteStringValue(setting.Unit is "" or "clicks" ? $"{number:0.###}" : $"{number:0.###} {setting.Unit}");
        json.WriteStringValue(car.InCockpit.Contains(setting.Id) ? "from the seat" : car.InPits.Contains(setting.Id) ? "at a stop" : "in the garage");
        json.WriteStringValue(string.Join(" ", ((string[])[OwnName(setting), setting.Effect, setting.Note, float.IsNaN(setting.Off) ? "" : $"{setting.Off:0.###} is off."]).Where(text => text.Length > 0)));
        json.WriteEndArray();
    }

    /// <summary>"Gain" stands nowhere in LMU: there it is the power cut, and that is what he looks for on his screen.</summary>
    private static string OwnName(SettingFacts setting) => setting.Id.Split('-').All(word => setting.Name.Contains(word, StringComparison.OrdinalIgnoreCase)) ? "" : $"His garage calls it {setting.Name}.";

    private static void Height(Utf8JsonWriter json, RideHeightTarget height)
    {
        if (!float.IsNaN(height.Front)) json.WriteNumber("best_front_ride_height_at_speed_mm", height.Front);
        if (!float.IsNaN(height.Rear)) json.WriteNumber("best_rear_ride_height_at_speed_mm", height.Rear);
        if (height.Note.Length > 0) json.WriteString("ride_height", height.Note);
    }

    /// <summary>What keeps the balance beside another wing: one of the two ends.</summary>
    private static void Wing(Utf8JsonWriter json, WingRule wing)
    {
        if (Words("One more of wing", wing.FrontPerStepUp, wing.RearPerStepUp) is { Length: > 0 } up) json.WriteString("more_wing", up);
        if (Words("One less of wing", wing.FrontPerStepDown, wing.RearPerStepDown) is { Length: > 0 } down) json.WriteString("less_wing", down);
        if (!float.IsNaN(wing.MostDownforceWing)) json.WriteString("most_downforce", $"at wing {wing.MostDownforceWing:0.#}, more only slows it down");

        static string Words(string what, float front, float rear)
        {
            var ends = new[] { (End: "the front", By: front), (End: "the rear", By: rear) }.Where(end => end.By != 0 && !float.IsNaN(end.By)).Select(end => $"{end.End} {MathF.Abs(end.By):0.#} mm {(end.By > 0 ? "higher" : "lower")}").ToList();
            return ends.Count == 0 ? "" : $"{what} keeps the balance with about {string.Join(" or ", ends)}.";
        }
    }

    private static int Place(IReadOnlyList<string> order, string id)
    {
        for (var place = 0; place < order.Count; place++) if (order[place] == id) return place;
        return order.Count;
    }

    /// <summary>As the values on the car are called.</summary>
    private static string Plain(string id) => id.Replace('-', '_');
}
