using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;

namespace AEAssist4.CombatRoutine.Tests;

// 热键输入源的录制替身（S16）：每次 `Capture` 记一次调用，并把 `isPaused`/`inCombat` 原样写回状态。
//
// 两处调用点（`CombatRoutineHotkeysTests` 与 `HotkeyCaptureTests`）原先各持一份：只有前者数 `Captures`。
// 数调用次数对"每帧恰好采样一次"这条断言是必需的，所以合并后一律保留；不数的那边多一个从不读的计数器，
// 不改变任何行为。
internal sealed class RecordingInput : ICombatHotkeyInput
{
    public HostInputState State { get; set; }

    public int Captures { get; private set; }

    public HostInputState Capture(bool isPaused, bool inCombat)
    {
        Captures++;
        return State with { IsPaused = isPaused, InCombat = inCombat };
    }
}
