using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;

namespace AEAssist4.CombatRoutine.Tests;

// 热键输入源的录制替身：统计 `Capture` 次数并将 `isPaused`/`inCombat` 写回状态。
public sealed class RecordingInput : ICombatHotkeyInput
{
    public HostInputState State { get; set; }

    public int Captures { get; private set; }

    public HostInputState Capture(bool isPaused, bool inCombat)
    {
        Captures++;
        return State with { IsPaused = isPaused, InCombat = inCombat };
    }
}
