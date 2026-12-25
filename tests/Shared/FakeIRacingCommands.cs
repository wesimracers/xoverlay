using Wsr.Core.Games.IRacing;

namespace Wsr.Tests;

/// <summary>What the fake game does with the two official commands. Like the real one it never answers: the numbers in the next rows change, or they do not.</summary>
internal sealed partial class FakeIRacing
{
    private readonly Queue<(int Tick, GameMessage Message)> _mail = new();
    private bool _writesFiles;

    /// <summary>Everything that has arrived so far.</summary>
    public List<GameMessage> Received { get; } = [];
    /// <summary>Rows until a command shows.</summary>
    public int AnswersAfter { get; set; } = 2;
    /// <summary>Windows holds the messages back, for example because the game runs as administrator.</summary>
    public bool IsDeaf { get; set; }
    /// <summary>Bits as in PitSvFlags: four wheels, fuel, windscreen, fast repair.</summary>
    public uint PitServices { get; set; }
    public float PitFuel { get; set; }
    public int PitTyre { get; set; }
    /// <summary>The car keeps fuel in steps of so many litres and rounds down.</summary>
    public float FuelStep { get; set; } = 1;
    /// <summary>The car has one switch for all four tyres, or one for each side.</summary>
    public bool ChangesAllTyres { get; set; }
    public bool ChangesSides { get; set; }
    /// <summary>What the automatic fuel of the game wants, 0 = switched off. It soon overwrites everything else.</summary>
    public float AutoFuel { get; set; }

    public void Receive(GameMessage message)
    {
        Received.Add(message);
        if (!IsDeaf) _mail.Enqueue((Tick + AnswersAfter, message));
    }

    private void AnswerCommands()
    {
        while (_mail.TryPeek(out var mail) && mail.Tick <= Tick)
        {
            _mail.Dequeue();
            if ((mail.Message.Command & 0xFFFF) == 10) _writesFiles = mail.Message.Command >> 16 == 1;
            else Service(mail.Message.Command >> 16, mail.Message.Amount);
        }
        if (AutoFuel > 0 && Tick % 40 == 0) PitFuel = AutoFuel;
        Set("dpFuelAutoFillActive", AutoFuel > 0 ? 1 : 0);
        Set("PitSvFlags", PitServices);
        Set("PitSvFuel", PitFuel);
        Set("PitSvTireCompound", PitTyre);
        Set("IsDiskLoggingEnabled", _writesFiles ? 1 : 0);
        Set("IsDiskLoggingActive", _writesFiles && _row[_vars["IsOnTrack"].Start] != 0 ? 1 : 0);
    }

    private void Service(uint command, int amount)
    {
        switch (command)
        {
            case 1: PitServices |= 0x20; break;
            case 2:
                PitServices |= 0x10;
                if (amount > 0) PitFuel = MathF.Floor(amount / FuelStep) * FuelStep;
                break;
            case >= 3 and <= 6: PitServices |= ChangesAllTyres ? 0xFu : ChangesSides ? 5u << (int)((command - 3) & 1) : 1u << (int)(command - 3); break;
            case 7: PitServices &= ~0xFu; break;
            case 8: PitServices |= 0x40; break;
            case 9: PitServices &= ~0x20u; break;
            case 10: PitServices &= ~0x40u; break;
            case 11: PitServices &= ~0x10u; break;
            case 12: PitTyre = amount; break;
            default: throw new InvalidOperationException($"The app sent pit command {command}, which it never needs.");
        }
    }
}
