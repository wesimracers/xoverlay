namespace Wsr.Core.Buttons;

/// <summary>
/// Windows takes a hook away without a word when the PC was too busy to answer in time. Raw input still sees every key, so
/// it can testify: after two presses that the hook has not counted, a fresh hook has to go in. One may be missing at any
/// time, because raw input can be the faster of the two.
/// </summary>
public sealed class HookWitness
{
    private int _counted, _missing;

    /// <param name="counted">All presses the hook has counted so far.</param>
    public void Start(int counted) => (_counted, _missing) = (counted, 0);

    /// <summary>Raw input has seen a press. True = the hook is gone.</summary>
    public bool SawPress(int counted)
    {
        _missing = Math.Max(0, _missing + 1 - (counted - _counted));
        _counted = counted;
        if (_missing < 2) return false;
        _missing = 0;
        return true;
    }
}
