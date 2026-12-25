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
        if (row % 12 == 0) _game.WriteTiming();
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
