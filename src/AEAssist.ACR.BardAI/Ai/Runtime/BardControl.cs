namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 玩家手动控制层：把"这一段时间别爆发 / 别挂 DoT / 这些技能别用"变成策略能看见的事实。
/// 三个输入源合流到同一个状态：
/// 1. **设置**（控制面板的开关与禁用清单）——每帧由 resolver 从 typed setting 同步进来；
/// 2. **定时抑制**（热键命令"停爆发 60 秒"）——按帧时间倒数，到期自动恢复；
/// 3. **训练场景**（见训练器的 `EpisodeScenario`）——训练时直接写这份状态，不经过设置。
/// **只由策略线程读写**（resolver / 命令回调都在框架线程）：不加锁、不做跨线程发布。
/// 定时器用**帧时间**而不是真实时钟——调度链上只有一个时间来源，混用两个时基会立刻出现负差值。
/// </summary>
public sealed class BardControl
{
    // 设置来源：true 表示玩家把这个类别整个关掉了。
    private bool _burstDisabled;
    private bool _dotDisabled;

    // 禁用名单的位图；位序号就是 <see cref="BardAction"/> 的枚举值。
    private ulong _banned;

    // 定时抑制的剩余毫秒（热键命令写入，按帧时间倒数）。
    private long _burstSuppressRemainingMs;
    private long _dotSuppressRemainingMs;

    // 上一次推进用的帧时刻：同一帧会被两条 lane 各问一次，只应倒数一次。
    private long _lastAdvanceMs = long.MinValue;

    /// <summary>爆发是否被关掉（设置开关或定时抑制任一成立）。</summary>
    public bool BurstBlocked => _burstDisabled || _burstSuppressRemainingMs > 0;

    /// <summary>DoT 维持是否被关掉（设置开关或定时抑制任一成立）。</summary>
    public bool DotBlocked => _dotDisabled || _dotSuppressRemainingMs > 0;

    public ulong BannedActions => _banned;

    /// <summary>
    /// 从设置同步一次：<paramref name="burstDisabled"/>/<paramref name="dotDisabled"/> 是"关闭"语义，
    /// 与开关控件上"启用"的默认值相反，换算只发生在这里。
    /// </summary>
    public void ApplySettings(bool burstDisabled, bool dotDisabled, ulong banned)
    {
        _burstDisabled = burstDisabled;
        _dotDisabled = dotDisabled;
        _banned = banned;
    }

    /// <summary>按帧时间推进定时抑制；同一时刻重复调用是 no-op，时间轴倒退时只重新锚定。</summary>
    public void Advance(long nowMs)
    {
        if (nowMs == _lastAdvanceMs)
            return;
        if (_lastAdvanceMs != long.MinValue && nowMs > _lastAdvanceMs)
        {
            var delta = nowMs - _lastAdvanceMs;
            _burstSuppressRemainingMs = Math.Max(0, _burstSuppressRemainingMs - delta);
            _dotSuppressRemainingMs = Math.Max(0, _dotSuppressRemainingMs - delta);
        }

        // 时间轴倒退 = 换了一场战斗（模拟器/训练器每场从 0 开始）。此时不扣减，只重新锚定；
        // 玩家按下时的意愿还在，剩余时长继续走完。
        _lastAdvanceMs = nowMs;
    }

    /// <summary>临时关掉爆发 <paramref name="durationMs"/> 毫秒；已有更长的抑制时保留更长的那个。</summary>
    public void SuppressBurst(long durationMs) =>
        _burstSuppressRemainingMs = Math.Max(_burstSuppressRemainingMs, Math.Max(0, durationMs));

    /// <summary>临时关掉 DoT 维持 <paramref name="durationMs"/> 毫秒。</summary>
    public void SuppressDot(long durationMs) =>
        _dotSuppressRemainingMs = Math.Max(_dotSuppressRemainingMs, Math.Max(0, durationMs));

    /// <summary>清掉定时抑制（保留设置开关与禁用名单）。</summary>
    public void ClearTimedSuppression()
    {
        _burstSuppressRemainingMs = 0;
        _dotSuppressRemainingMs = 0;
    }

    /// <summary>这个动作是否被手动禁止（禁用名单 + 爆发/DoT 类别开关）。</summary>
    public bool IsBlocked(BardAction action) => IsBlockedBy(action, BurstBlocked, DotBlocked, _banned);

    /// <summary>
    /// 纯判定：给定"爆发/DoT 是否关掉 + 禁用位图"，这个动作现在能不能用。
    /// **训练器与包共用这一条**，两边对"禁用"的理解不可能是两套。
    /// </summary>
    public static bool IsBlockedBy(BardAction action, bool burstBlocked, bool dotBlocked, ulong banned)
    {
        // 爆发射击是唯一的保底填充：禁掉它等于让 GCD lane 没有候选，整场不出手。
        // 所以名单**对它无效**——这是"别把循环关死"的下界，不是偏好。
        if (action != BardAction.BurstShot && (banned & (1UL << (int)action)) != 0)
            return true;

        ref readonly var def = ref BardActions.Of(action);
        if (burstBlocked && (def.Tags & (BardActionTag.BurstBuff | BardActionTag.BurstCooldown)) != 0)
            return true;
        if (dotBlocked && (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
            return true;
        return false;
    }

    /// <summary>把设置里的动作 key 列表翻成位图；不认识的 key 与保底填充按"没写"处理。</summary>
    public static ulong ParseBannedActions(IReadOnlyList<string> keys)
    {
        var mask = 0UL;
        for (var index = 0; index < keys.Count; index++)
        {
            if (!BardActions.TryParseKey(keys[index], out var action))
                continue;
            if (action == BardAction.BurstShot)
                continue;
            mask |= 1UL << (int)action;
        }

        return mask;
    }
}
