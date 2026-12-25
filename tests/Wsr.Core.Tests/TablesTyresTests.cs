using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class TablesTyresTests
{
    private const int Cold2 = 0x1F5FBF, Cold = 0x1E3A5C, Good = 0x1F2630, Hot = 0x8A5A00, Hot2 = 0xC62828;

    private sealed class Tyres
    {
        public readonly float[] Temperatures = [.. Enumerable.Repeat(85f, 12)];
        public float Tread = 0.72f, Pressure = float.NaN, Best = float.NaN;
        private readonly OverlayContext _context;

        /// <summary>A game that measures all the time.</summary>
        public Tyres(Sim sim = Sim.LeMansUltimate, LookSettings? look = null, string pressures = "off")
        {
            _context = TablesStage.Alone(sim, show: Show);
            Picture = TablesStage.Draw(new TyresOverlay(), _context, TablesStage.With(("pressure", pressures)), look);
        }

        public TablePicture Picture { get; }

        private void Show(Frame frame)
        {
            frame.Cars[0].Tyre = 'M';
            Temperatures.CopyTo(frame.Player.CarcassTemp, 0);
            Array.Fill(frame.Player.TyreWear, Tread);
            Array.Fill(frame.Player.TyrePressure, Pressure);
            frame.Player.OptimalTyreTemp = Best;
        }

        public TablePicture Next()
        {
            var race = _context.Race;
            race.Frame.Clock += 1;
            race.Frame.SessionTime += 1;
            Show(race.Frame);
            race.Update(race.Frame, race.Info);
            Picture.Again();
            return Picture;
        }

        public int Of(int color) => Picture.Count(DrawKind.Fill, Rgba.Rgb(color));
    }

    [Fact]
    public void Good_tyres_have_no_colour_so_one_hot_shoulder_stands_out()
    {
        var tyres = new Tyres();
        Assert.Equal((12, 0), (tyres.Of(Good), tyres.Of(Hot)));
        tyres.Temperatures[8] = 97;
        tyres.Next();
        Assert.Equal((11, 1), (tyres.Of(Good), tyres.Of(Hot)));
        // The number and a small arrow say it without colour.
        Assert.Equal(1, tyres.Picture.Count(DrawKind.Shape, tyres.Picture.Style.Theme.Key));
        tyres.Temperatures[8] = 110;
        tyres.Next();
        Assert.Equal(1, tyres.Of(Hot2));
        Assert.Equal(2, tyres.Picture.Count(DrawKind.Shape, tyres.Picture.Style.Theme.Key));
    }

    [Fact]
    public void A_colour_goes_back_only_two_degrees_behind_its_limit()
    {
        var tyres = new Tyres();
        foreach (var (temperature, color) in new[] { (96f, Hot), (94f, Hot), (92f, Good), (94f, Good), (96f, Hot), (74f, Cold), (76f, Cold), (78f, Good), (59f, Cold2), (61f, Cold2), (63f, Cold) })
        {
            tyres.Temperatures[0] = temperature;
            tyres.Next();
            Assert.True(tyres.Of(color) == (color == Good ? 12 : 1), $"{temperature} degrees");
        }
    }

    [Fact]
    public void A_game_that_names_the_best_temperature_moves_the_limits()
    {
        var tyres = new Tyres { Best = 100 };
        tyres.Temperatures[0] = 108;
        tyres.Next();
        Assert.Equal((1, 11), (tyres.Of(Good), tyres.Of(Cold)));
    }

    [Fact]
    public void Tread_has_a_number_and_a_bar_that_gets_a_colour_when_it_costs_time()
    {
        var tyres = new Tyres();
        var theme = tyres.Picture.Style.Theme;
        Assert.Equal(4, tyres.Picture.Texts.Count(text => text.Text == "72%"));
        Assert.Equal((0, 0), (tyres.Picture.Count(DrawKind.Fill, theme.Caution), tyres.Picture.Count(DrawKind.Fill, theme.Loss)));
        tyres.Tread = 0.45f;
        Assert.Equal(4, tyres.Next().Count(DrawKind.Fill, theme.Caution));
        tyres.Tread = 0.2f;
        Assert.Equal(4, tyres.Next().Count(DrawKind.Fill, theme.Loss));
        Assert.Contains("MEDIUM", tyres.Picture.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Pressures_are_shown_to_whoever_wants_them_where_the_game_measures_them()
    {
        // The driver has said that they do not matter for now.
        Assert.False(new TyresOverlay().Spec.Options.OfType<SwitchOption>().Single(option => option.Id == "pressure").Default);
        Assert.DoesNotContain(new Tyres { Pressure = 168.4f }.Next().Texts, text => text.Text.Contains("kPa", StringComparison.Ordinal));
        Assert.DoesNotContain(new Tyres(pressures: "on").Picture.Texts, text => text.Text.Contains("kPa", StringComparison.Ordinal));
        Assert.Equal(4, new Tyres(pressures: "on") { Pressure = 168.4f }.Next().Texts.Count(text => text.Text == "168 kPa"));
        Assert.Equal(4, new Tyres(look: new LookSettings { MetricUnits = false }, pressures: "on") { Pressure = 168.4f }.Next().Texts.Count(text => text.Text == "24.4 psi"));
    }

    [Fact]
    public void In_iRacing_the_age_is_always_there_and_old_numbers_are_grey()
    {
        // The driver has just been in the pits: then the game shows what it has measured.
        var measured = false;
        var context = TablesStage.Alone(show: frame =>
        {
            frame.Cars[0].Tyre = 'D';
            Array.Fill(frame.Player.CarcassTemp, measured ? 88 : 60);
            Array.Fill(frame.Player.TyreWear, measured ? 0.81f : 1);
        });
        var picture = TablesStage.Draw(new TyresOverlay(), context);
        Assert.EndsWith("MEASURED IN THE PITS", picture.Lines[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(picture.Texts, text => text.Text.EndsWith('%'));
        measured = true;
        Laps(17);
        Assert.EndsWith("THIS LAP", picture.Lines[^1], StringComparison.Ordinal);
        Assert.Equal(picture.Style.Theme.Key, picture.Texts.First(text => text.Text == "88").Color);
        Laps(19);
        Assert.EndsWith("2 LAPS AGO", picture.Lines[^1], StringComparison.Ordinal);
        Laps(21);
        Assert.EndsWith("4 LAPS AGO", picture.Lines[^1], StringComparison.Ordinal);
        Assert.Equal(picture.Style.Theme.Off, picture.Texts.First(text => text.Text == "88").Color);

        void Laps(int done)
        {
            var race = context.Race;
            (race.Frame.Cars[0].LapsCompleted, race.Frame.Cars[0].Lap) = (done, done + 1);
            for (var i = 0; i < 3; i++)
            {
                race.Frame.Clock += 1;
                race.Frame.SessionTime += 1;
                race.Frame.Cars[0].SeenAt = race.Frame.SessionTime;
                Array.Fill(race.Frame.Player.CarcassTemp, 88);
                Array.Fill(race.Frame.Player.TyreWear, 0.81f);
                race.Update(race.Frame, race.Info);
            }
            picture.Again();
        }
    }

    [Fact]
    public void A_long_stint_on_a_tyre_with_a_long_name_does_not_run_into_the_text_beside_it()
    {
        var context = TablesStage.Alone(show: frame => (frame.Cars[0].Tyre, frame.Cars[0].LapsCompleted, frame.Cars[0].Lap) = ('M', 114, 115));
        context.Race.Pits[0].TyresFrom = 0;
        var picture = TablesStage.Draw(new TyresOverlay(), context);
        Assert.StartsWith("MEDIUM 114 LAPS", picture.Lines[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(picture.Texts, text => picture.Texts.Exists(other => text.Covers(other)));
    }

    [Fact]
    public void While_the_driver_arranges_his_overlays_an_example_stands_where_nothing_is_measured()
    {
        var (nothing, measured) = (TablesStage.Alone(), TablesStage.Alone(Sim.LeMansUltimate, show: frame => Array.Fill(frame.Player.CarcassTemp, 88)));
        var (empty, real) = (TablesStage.Draw(new TyresOverlay(), nothing), TablesStage.Draw(new TyresOverlay(), measured));
        Assert.Equal(16, empty.Texts.Count(text => text.Text == "--"));
        nothing.Example = measured.Example = true;
        empty.Again();
        Assert.Equal((10, 1, 1), (Fills(empty, Good), Fills(empty, Hot), Fills(empty, Cold)));
        Assert.EndsWith("2 LAPS AGO", empty.Lines[^1], StringComparison.Ordinal);
        real.Again();
        Assert.Equal(12, real.Texts.Count(text => text.Text == "88"));

        static int Fills(TablePicture picture, int color) => picture.Count(DrawKind.Fill, Rgba.Rgb(color));
    }

    [Fact]
    public void The_outer_edge_is_outside_on_both_sides()
    {
        var tyres = new Tyres();
        for (var i = 0; i < 12; i++) tyres.Temperatures[i] = 76 + i;
        tyres.Next();
        // As the game counts: left, middle, right of every tyre, seen from behind the car.
        Assert.Equal("76 77 78 79 80 81", tyres.Picture.Lines[0]);
        Assert.Equal("82 83 84 85 86 87", tyres.Picture.Lines.First(line => line.StartsWith("82", StringComparison.Ordinal)));
    }
}
