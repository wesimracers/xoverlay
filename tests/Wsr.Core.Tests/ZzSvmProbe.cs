using System.Diagnostics;
using System.Text;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Setup;

namespace Wsr.Core.Tests;

public sealed class ZzSvmProbe
{
    [Fact]
    public void How_long_it_takes_to_find_the_name_among_many()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-svm");
        var random = new Random(4);
        string Text(string car, int seed)
        {
            var choice = new Random(seed);
            var text = new StringBuilder($"VehicleClassSetting=\"GT3 {car} WEC2025\"\r\nUpgradeSetting=(0,0,0,0)\r\n\r\n[GENERAL]\r\nNotes=\"\"\r\n");
            foreach (var section in new[] { "FRONTWING", "REARWING", "BODYAERO", "SUSPENSION", "CONTROLS", "ENGINE", "DRIVELINE", "FRONTLEFT", "FRONTRIGHT", "REARLEFT", "REARRIGHT", "BASIC" })
            {
                text.Append($"\r\n[{section}]\r\n");
                for (var i = 0; i < 14; i++) { var at = choice.Next(3) == 0 ? choice.Next(30) : i; text.Append($"Value{i}OfThisPartSetting={at}//{at * 1.5} N/mm\r\n"); }
            }
            return text.ToString();
        }
        var cars = Enumerable.Range(1, 12).Select(i => $"Maker{i}_Car{i}_LMGT3_Evo").ToArray();
        for (var track = 0; track < 13; track++)
        {
            var place = folder.CreateSubdirectory($"Track {track}");
            foreach (var car in cars) for (var i = 0; i < 8; i++) File.WriteAllText(Path.Combine(place.FullName, $"{car} R{i}.svm"), Text(car, random.Next()));
        }
        var onCar = SvmFile.Read(Encoding.UTF8.GetBytes(Text(cars[3], 77)), "")!;
        var out_ = $"PROBE svm: {Directory.GetFiles(folder.FullName, "*.svm", SearchOption.AllDirectories).Length} files of {new FileInfo(Directory.GetFiles(folder.FullName, "*.svm", SearchOption.AllDirectories)[0]).Length} bytes, {onCar.Values.Count} values:";
        foreach (var round in new[] { "first", "again" })
        {
            var saved = new SavedSetups();
            foreach (var look in new[] { "first look", "second look", "third look" })
            {
                var (clock, bytes) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
                saved.NameOf(onCar, folder);
                out_ += $" {round} {look} {clock.Elapsed.TotalMilliseconds:F0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1048576.0:F1} MB;";
            }
        }
        folder.Delete(true);
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.GetTempPath(), "probe-svm.txt"), out_ + "\r\n");
    }
}
