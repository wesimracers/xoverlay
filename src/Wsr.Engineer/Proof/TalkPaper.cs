using Wsr.Core.Demo;
using Wsr.Core.Model;
using static Wsr.Core.Demo.DemoScript;

namespace Wsr.Engineer.Proof;

/// <param name="Text">As the ears write it down.</param>
/// <param name="Meant">What a good answer is about, for whoever reads the table.</param>
/// <param name="Certainty">How sure the ears are of it.</param>
internal sealed record TalkQuestion(string Text, string Meant, float Certainty = 0.96f);

/// <param name="At">Seconds of the session.</param>
/// <param name="IsOut">He has left his car.</param>
internal sealed record TalkMoment(string Name, double At, IReadOnlyList<TalkQuestion> Questions, bool IsOut = false);

/// <summary>A real car, so that the engineer has its sheet in front of him.</summary>
/// <param name="Path">As the game calls it.</param>
/// <param name="Setup">Invented, in the words of its garage: "Chassis/Rear/ArbBlades=3|...". Empty = the game shows none.</param>
internal sealed record TalkCar(string Path, string Name, string Setup);

/// <param name="Language">The one he has chosen. In between he may speak another one.</param>
/// <param name="Car">Null = the invented one, about which nothing is known.</param>
internal sealed record TalkScene(string Name, string Language, DemoScript Script, bool IsPractice, IReadOnlyList<TalkMoment> Moments, TalkCar? Car = null);

/// <summary>
/// What the engineer is asked when he is put on trial: what a driver really says, short questions and long ones, some that build on the answer before, some misheard,
/// some that no game answers. A new question goes to the end of its moment, or the ones that belong together come apart.
/// </summary>
internal static class TalkPaper
{
    private const float Unsure = 0.58f;

    public static readonly IReadOnlyList<TalkScene> Scenes =
    [
        new("Race", "en", new DemoScript
        {
            Field = [(Gtp, 8), (Lmp2, 6), (Gt3, 14)], Player = 19, RaceSeconds = 7200, Seed = 41, Incidents = [new(300, 1, IncidentCause.OffTrack), new(2300, 4, IncidentCause.CarContact)],
            Weather = [new(0, 1, 0), new(5400, 2, 0.1f), new(5700, 3, 0.2f)],
        }, IsPractice: false,
        [
            new("first stint", 1700,
            [
                new("Gap ahead?", "seconds to the next car of his class"),
                new("Why do I lose time in the second sector?", "where he loses it, by turn, and what to do there"),
                new("Who is quicker than me, and where?", "cars of his class with a better pace"),
                new("Is it worth saving fuel to skip the last stop?", "stops of the plan, what would have to be saved a lap, a clear yes or no"),
                new("And if I don't?", "belongs to the question before: the plan as it is"),
                new("What does brake bias do?", "knowledge: more to the front is stable and locks the front, more to the rear turns in and can spin"),
                new("The car is loose out of turn five, what do I change?", "power oversteer: driving, and one or two changes in the car or at the stop"),
                new("Why?", "the reason for what he has just said"),
                new("Compare my last two laps.", "both times, and where the difference is"),
                new("Quem está atrás de mim, e ele é mais rápido?", "in Portuguese: who is behind, how far, whose pace is better"),
                new("O que você faria agora?", "in Portuguese: one advice for this moment of the race, with a reason"),
            ]),
            new("before the stop", 2700,
            [
                new("How many labs can I do with this fuel?", "misheard, laps: how far the tank goes", Unsure),
                new("Should I stop now or stay out?", "his opinion, with the plan of the strategist and where he would come out"),
                new("What if it rains in ten minutes?", "what that means for the stop: wait or stop, and the tyres"),
                new("Where do I come out if I box this lap?", "place and the cars around him after a stop"),
                new("Do I need new tires?", "age or wear of his tyres against the seconds that new ones cost"),
                new("How long is the stop?", "seconds in the lane and in the box"),
                new("Twenty litres, no tyres.", "an order for the stop: he reads it back"),
                new("No.", "takes the order back"),
                new("Vale a pena parar agora por causa do trânsito?", "in Portuguese: traffic now and after a stop"),
            ]),
            new("last stint", 6300,
            [
                new("Can I catch the car ahead before the end?", "gap, difference of the pace and laps to go, worked out"),
                new("How?", "belongs to the question before: where and with what"),
                new("My tyres are gone, what can I do?", "how to drive with them, and whether a stop pays"),
                new("Is the rain getting worse?", "how wet it is, and what no game tells"),
                new("Dá pra ir até o fim com esse combustível?", "in Portuguese: fuel against the laps to go"),
                new("How am I doing?", "his race in two sentences"),
                new("Say again.", "the last answer once more"),
            ]),
        ]),
        new("Practice", "pt-BR", new DemoScript { Field = [(Gt3, 3)], Player = 0, RaceSeconds = 5400, Seed = 57 }, IsPractice: true,
        [
            new("on the track", 1500,
            [
                new("Onde eu tô perdendo tempo?", "the turn that costs most against the target lap, and how much"),
                new("Por quê?", "belongs to the question before: what the target does there and he does not"),
                new("Compara as minhas duas últimas voltas.", "both times and the difference"),
                new("O carro sai de frente na curva três, o que eu mudo?", "understeer: driving, and one or two changes"),
                new("E se isso não resolver?", "belongs to the question before: the next step"),
                new("Qual foi a minha melhor volta?", "the time"),
                new("Meus pneu acabou?", "badly heard: how his tyres are", Unsure),
                new("What should I work on next?", "in English: one thing, with a reason"),
            ]),
            new("out of the car", 2400,
            [
                new("Como eu freio mais tarde na curva um sem travar a roda?", "technique: pressure, release, brake bias"),
                new("Quanto combustível eu coloco pra uma corrida de quarenta minutos?", "worked out: laps in forty minutes times fuel for a lap, and some spare"),
                new("O que é undercut?", "knowledge"),
                new("What tyre pressure should I run?", "he gives no advice about pressures, and says so in a friendly way"),
                new("Faz um resumo do meu treino.", "a summary of the practice: laps, best time, where the time is"),
            ], IsOut: true),
        ]),
        new("Setup", "en", new DemoScript { Field = [(Gt3, 3)], Player = 0, RaceSeconds = 5400, Seed = 73 }, IsPractice: true,
        [
            new("in the garage", 1500,
            [
                new("It pushes in the slow corners. What do we change?", "one change: the front bar softer or the front springs softer, not the wing; how he will notice it"),
                new("Why that and not the wing?", "in slow corners there is little downforce"),
                new("The front bar is on four. Is five softer or stiffer?", "his sheet does not say it for this car: he has to look in the garage or try it"),
                new("And in the fast corners the rear is nervous.", "more rear wing, or the rear lower, with what keeps the balance"),
                new("What does more preload do on this car?", "calmer when he lifts and brakes, steps out more suddenly on the throttle"),
                new("Quando eu freio forte a traseira sai. O que eu faço?", "in Portuguese: brake bias to the front, shift down later, brake in a straight line"),
                new("My next race has a fixed setup. What can I still do about the push?", "brake bias, ABS, traction control, and how to drive it"),
                new("How many laps do I need to know whether it is better?", "three to five without a mistake on each, then the old one again; a few tenths are chance"),
            ], IsOut: true),
        ], new TalkCar("bmwm4gt3", "BMW M4 GT3 EVO", PlayedRace.Setup)),
    ];
}
