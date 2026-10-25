using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

/// <summary>
/// 热键门被挡下时的解释：把"这一次按键为什么没有被派发"压成一行固定格式的文本。
/// </summary>
///
/// <remarks>
/// 存在的理由是一条真机事实：热键采样换到 Dalamud 的 <c>IKeyState</c> 之前，热键**从未命中过**，
/// 而当时整份日志里没有一行能说出是哪一道门挡的——判据散在
/// <c>RotationUiService.EvaluateHotkeys</c> 开头那几条布尔条件里，只有读代码的人看得见。
/// 这里把它们摊成一行：六个布尔量全写出来（被拦的那一个自己就是 <c>stopped=True</c> 这种形态），
/// 再加上"按住了几个热键键位"与"被挡下的是哪个键位"。用户手里按的是键，所以
/// <c>blocked=</c> 后面是 <see cref="HotkeyFormatter.Format"/> 出来的键位，不是热键 key。
///
/// **纯函数**：不碰会话、不碰 ImGui、不写日志。它只回答"该不该报、报什么"——
/// 落盘由调用方（<c>RotationUiService.Session</c> 的日志点）另做，限流也在那边。
/// </remarks>
internal static class HotkeyGateDiagnosis
{
    /// <summary>
    /// 这一拍要不要报一条、报什么；<c>null</c> 表示"没有门在拦，或者拦了但没人按热键"。
    /// </summary>
    /// <param name="input">宿主输入状态：焦点 / 输入中 / 暂停 / 启用 / 停手 / 按住的键集合。</param>
    /// <param name="inCombat">
    /// 是否战斗中。单独传而不读 <c>input.InCombat</c>：战斗这条事实在调用方只有一处（<c>EvaluateHotkeys</c>
    /// 的 <c>outOfCombat</c>），并且战斗外那道门靠 <c>CombatOnly</c> 而不是靠这六个布尔量，
    /// 让调用方把它显式交进来，判据就不会在两处各自演化。
    /// </param>
    /// <param name="effective">
    /// **当前生效**的热键：会话里的覆盖优先于声明里的 <c>DefaultChord</c>，由调用方组装。
    /// 这里不查会话是刻意的——纯函数拿不到覆盖就必然要报一个用户在界面上已经改掉的旧键位，
    /// 而"报出来的键和我手里的键不是同一个"正是这条日志最不能犯的错。
    /// 列表只需包含已启用的热键（禁用的本来就不派发，把它算成"被门挡住"是谎报）。
    /// </param>
    public static string? Describe(HostInputState input, bool inCombat, IReadOnlyList<(string Key, HotkeyChord Chord, bool CombatOnly)> effective)
    {
        // 六条布尔门：与 `EvaluateHotkeys` 开头那个早返回一一对应。`_closed`（会话已关闭）不在这里：
        // 那是会话生命周期而不是输入事实，而且关闭路径上热键表已经清空，调用方根本不会走到这里。
        var gated = !input.IsFocused || input.IsTyping || input.IsPaused || !input.IsEnabled || input.IsStopped;

        var held = 0;
        var firstHeld = default(HotkeyChord);
        var firstCombatOnly = default(HotkeyChord);
        var combatOnlyBlocked = false;
        foreach (var item in effective)
        {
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
            return null;

        // 被挡下的键位：六个布尔门在拦时按住的所有键位都被挡（报声明序第一条）；
        // 只有战斗那一层在拦时报那个 `CombatOnly` 的键位——报第一条会指错。
        var blocked = gated ? firstHeld : firstCombatOnly;
        // 格式固定、便于 grep：六个布尔量全写出来，被拦的那一个是 `stopped=True` / `focused=False` 这种形态。
        // `held` 数的是"按住的热键条目数"：两条热键绑同一个键就是 2，它们确实都被挡着。
        return $"hotkey gate: focused={input.IsFocused} typing={input.IsTyping} paused={input.IsPaused} enabled={input.IsEnabled} stopped={input.IsStopped} combat={inCombat} held={held} blocked={HotkeyFormatter.Format(blocked)}";
    }
}
