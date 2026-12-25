using System.IO.MemoryMappedFiles;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Tests;

namespace Wsr.Pretender;

/// <summary>The memory of Le Mans Ultimate, or the one a plugin shows for rFactor 2: instruments sixty times and the timing table five times per second.</summary>
internal sealed class PretendEngine : IPretendGame
{
    private readonly FakeGame _game;
    private readonly List<(MemoryMappedFile File, MemoryMappedViewAccessor View, byte[] Data)> _shown = [];

    public PretendEngine(Sim sim, RaceSimulator race, Frame frame)
    {
        _game = new FakeGame(sim) { Track = race.Info.Track.Name };
        foreach (var (name, data) in _game.Blocks)
        {
            var file = MemoryMappedFile.CreateOrOpen(name, data.Length);
            _shown.Add((file, file.CreateViewAccessor(), data));
        }
        Show(race, frame, 0);
    }

    public void Show(RaceSimulator race, Frame frame, int row)
    {
        _game.Show(race, frame);
        // Here everybody has his box at the line.
        foreach (var car in _game.Cars) (car.PitBox, car.InGarage) = (race.Info.Track.LengthMetres, car.IsPlayer && frame.Player.InGarage);
        if (row % 12 == 0)
        {
            var hit = _game.Cars[row / 12 % _game.Cars.Count];
            _game.Text = (row / 12 % 5) switch
            {
                0 => $"<ChatMessage et=\"{row}\">Klatschmaul: Klatsch number {row} {new string('y', row / 12 % 300)}</ChatMessage>\n<Incident et=\"{frame.SessionTime:F1}\">{hit.Driver}({hit.Slot}) reported contact (999.50) with Immovable</Incident>\n",
                1 => $"<Incident et=\"{frame.SessionTime:F1}\">{hit.Driver}({hit.Slot}) reported contact (888.50) with Immovable</Incident>\n", _ => "",
            };
            _game.WriteTiming();
        }
        _game.WriteInstruments();
        foreach (var (_, view, data) in _shown) view.WriteArray(0, data, 0, data.Length);
    }

    public void Receive(uint message, uint command, int amount)
    {
    }

    public void Dispose()
    {
        foreach (var (file, view, _) in _shown)
        {
            view.Dispose();
            file.Dispose();
        }
    }
}
