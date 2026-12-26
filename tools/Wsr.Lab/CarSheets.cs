using System.Text;
using Wsr.Core.Setup.Cars;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Handbook;

namespace Wsr.Lab;

/// <summary>What an AI gets to know about a car, and how much of its attention that and the handbook take.</summary>
internal static class CarSheets
{
    /// <param name="cars">Paths as the games write them, or "all" for a list of lengths.</param>
    public static int Run(string[] cars)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var library = new CarLibrary();
        if (cars is ["all"]) foreach (var car in library.All.OrderByDescending(car => CarSheet.Of(car).Length)) Console.WriteLine($"{CarSheet.Of(car).Length,6} characters  {car.Settings.Count,3} settings  {car.Name}");
        else foreach (var car in cars) Console.WriteLine(library.Find(car) is { } known ? CarSheet.Of(known).Replace("],[", "],\n[", StringComparison.Ordinal) + "\n" : $"{car}: nothing is known.");
        Console.WriteLine($"The handbook has {EngineerHandbook.Text.Length} characters.");
        return 0;
    }
}
