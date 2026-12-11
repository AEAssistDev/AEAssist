using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

/// <summary>热键被宿主门拦截的分类原因。</summary>
public enum HotkeyGateReason : byte
{
    /// <summary>未被拦截。</summary>
    None = 0,
    /// <summary>游戏窗口未聚焦。</summary>
    Unfocused,
    /// <summary>正在聊天框等文本输入。</summary>
    Typing,
    /// <summary>战斗调度已暂停。</summary>
    Paused,
    /// <summary>战斗调度未启用。</summary>
    Disabled,
    /// <summary>战斗调度已停止。</summary>
    Stopped,
    /// <summary>该热键仅限战斗中使用。</summary>
    CombatOnly,
}

/// <summary>最近一次热键被拦截的纯值诊断快照，供浮层瞬时反馈使用。</summary>
public readonly record struct HotkeyGateDiagnosisSnapshot(
    // 单调递增序号，便于浮层零分配检测新事件。
    long Sequence,
    // 拦截原因。
    HotkeyGateReason Reason,
    // 被拦截的热键组合。
    HotkeyChord BlockedChord,
    // 观察到的单调毫秒时间戳。
    long ObservedAtMs);

/// <summary>
/// 热键门拦截诊断：将按键未派发的原因格式化为单行文本（纯函数，无会话/UI/日志副作用）。
/// </summary>
internal static class HotkeyGateDiagnosis
{
    /// <summary>零分配判定本帧是否被宿主门或 CombatOnly 门拦截，并输出原因与被拦截键位。</summary>
    public static bool TryDiagnose(
        HostInputState input,
        bool inCombat,
        IReadOnlyList<(string Key, HotkeyChord Chord, bool CombatOnly)> effective,
        out HotkeyGateReason reason,
        out HotkeyChord blockedChord,
        out int heldCount)
    {
        // 五条输入布尔门：与 `EvaluateHotkeys` 开头提前退出分支的输入条件一一对应（不含 `_closed` 会话生命周期状态）：
        var gated = !input.IsFocused || input.IsTyping || input.IsPaused || !input.IsEnabled || input.IsStopped;

        var held = 0;
        var firstHeld = default(HotkeyChord);
        var firstCombatOnly = default(HotkeyChord);
        var combatOnlyBlocked = false;
        for (var i = 0; i < effective.Count; i++)
        {
            var item = effective[i];
            // 只判"键位被按住"，不判修饰键：门挡住的是所有热键，与这一下修饰键配不配得上无关。
            if (!input.IsKeyHeld(item.Chord.KeyCode))
                continue;
            held++;
            if (held == 1)
                firstHeld = item.Chord;
            // 第二道门：战斗外 `CombatOnly` 的热键一律不派发（靠 `_suppressedKeys` 生效，不在那六个布尔量里）。
            // 不单独算它的话，"战斗外按了只战斗的热键"会被报成"没有门在拦"。
            if (!inCombat && item.CombatOnly && !combatOnlyBlocked)
            {
                combatOnlyBlocked = true;
                firstCombatOnly = item.Chord;
            }
        }

        // **没人按住任何热键键位就不报。** 门关着是常态（暂停一下就是十几秒），而没人按键时刷这一行
        // 等于把日志变成噪声；这条日志的价值全在"我按了、它没响"的那一刻。
        if (held == 0 || (!gated && !combatOnlyBlocked))
        {
            reason = HotkeyGateReason.None;
            blockedChord = default;
            heldCount = 0;
            return false;
        }

        // 被挡下的键位：六个布尔门在拦时按住的所有键位都被挡（报声明序第一条）；
        // 只有战斗那一层在拦时报那个 `CombatOnly` 的键位——报第一条会指错。
        blockedChord = gated ? firstHeld : firstCombatOnly;
        heldCount = held;
        reason = !input.IsFocused ? HotkeyGateReason.Unfocused
            : input.IsTyping ? HotkeyGateReason.Typing
            : input.IsStopped ? HotkeyGateReason.Stopped
            : !input.IsEnabled ? HotkeyGateReason.Disabled
            : input.IsPaused ? HotkeyGateReason.Paused
            : HotkeyGateReason.CombatOnly;
        return true;
    }

    /// <summary>格式化为单行日志文本（仅在确定要写日志时调用，避免空帧或限流期内分配）。</summary>
    public static string Format(HostInputState input, bool inCombat, int held, HotkeyChord blocked)
        => $"hotkey gate: focused={input.IsFocused} typing={input.IsTyping} paused={input.IsPaused} enabled={input.IsEnabled} stopped={input.IsStopped} combat={inCombat} held={held} blocked={HotkeyFormatter.Format(blocked)}";

    /// <summary>返回本帧是否需要记录拦截诊断；无门拦截或未按住任何热键时返回 <c>null</c>。</summary>
    /// <param name="input">宿主输入状态。</param>
    /// <param name="inCombat">是否处于战斗中（与调用方 <c>EvaluateHotkeys</c> 口径一致）。</param>
    /// <param name="effective">当前已启用且生效的热键列表（含用户覆盖键位）。</param>
    public static string? Describe(HostInputState input, bool inCombat, IReadOnlyList<(string Key, HotkeyChord Chord, bool CombatOnly)> effective)
        => TryDiagnose(input, inCombat, effective, out _, out var blocked, out var held)
            ? Format(input, inCombat, held, blocked)
            : null;
}
