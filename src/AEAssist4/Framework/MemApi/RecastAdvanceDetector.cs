namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 复唱组在单帧的读数快照（最后触发动作 ID 与资源条已攒量），用于反查动作序号推进对应的动作。
/// </summary>
public readonly record struct RecastGroupSnapshot(uint ActionId, float Elapsed);

/// <summary>
/// 纯函数复唱推进检测器：从前后帧复唱组快照差异反查触发动作的组号。
/// 游戏动作序号不带动作 ID，且同动作连发时 ActionId 不变，故需同时检测 ActionId 变化与资源条回退。
/// </summary>
public static class RecastAdvanceDetector
{
    /// <summary>复唱组的组数上限（`ActionManager` 那张定长表的长度）。</summary>
    public const int GroupCapacity = 80;

    /// <summary>没有可判定的组（宁可不报）。</summary>
    public const int NotFound = -1;

    // 两级证据的强度。ActionId 变了是最明确的证据；同一动作又打了一发只能靠资源条回退推断。
    private const int SignalNone = 0;
    private const int SignalElapsedDrop = 1;
    private const int SignalActionChanged = 2;

    // "资源条被拉回去"的最小幅度（秒）。重新触发必然是整层/整圈的回落，
    // 而同一帧重读的浮点尾数抖动远小于这个数——两者必须分得开。
    private const float RetriggerEpsilonSeconds = 0.01f;

    /// <summary>组数上下界的检查用，避免快照长度与组号不齐时越界。</summary>
    private static bool InRange(int group, int length) => (uint)group < (uint)length;

    /// <summary>
    /// 判断刚被重新触发的组号。<paramref name="gcdGroup"/> 优先——
    /// plan 步骤绝大多数是 GCD，先把它认出来；认不出报 <see cref="NotFound"/>。
    /// </summary>
    public static int Resolve(ReadOnlySpan<RecastGroupSnapshot> previous, ReadOnlySpan<RecastGroupSnapshot> current, int gcdGroup)
    {
        if (Signal(previous, current, gcdGroup) != SignalNone)
            return gcdGroup;

        // 分两轮判定（ActionId 变化优先于资源条回退）：某些职业机制会重置冷却（资源条回退但未施放动作），
        // 优先匹配 ActionId 变化可避免误认出未发生的重置动作。
        var elapsedDrop = NotFound;
        for (var group = 0; group < current.Length; group++)
        {
            if (group == gcdGroup)
                continue;
            switch (Signal(previous, current, group))
            {
                case SignalActionChanged:
                    return group;
                case SignalElapsedDrop when elapsedDrop == NotFound:
                    elapsedDrop = group;
                    break;
            }
        }

        return elapsedDrop;
    }

    // 这个组给出的证据强度。读不到这个组（ActionId 为 0、快照长度不齐）一律按"没动过"处理：
    // 宁可少报，不许错报——错报会把别人的 attempt 结掉。
    private static int Signal(ReadOnlySpan<RecastGroupSnapshot> previous, ReadOnlySpan<RecastGroupSnapshot> current, int group)
    {
        if (!InRange(group, current.Length) || !InRange(group, previous.Length))
            return SignalNone;

        var now = current[group];
        if (now.ActionId == 0)
            return SignalNone;
        if (now.ActionId != previous[group].ActionId)
            return SignalActionChanged;
        // 同动作连发时 ActionId 不变，依赖资源条回退检测（组闲置时资源条只增不减）。
        return now.Elapsed < previous[group].Elapsed - RetriggerEpsilonSeconds ? SignalElapsedDrop : SignalNone;
    }
}

/// <summary>
/// 复唱组读数基线：每帧无条件更新上一帧观测，保证同动作连发时能对比到动作落地前的高位读数。
/// </summary>
public sealed class RecastGroupBaseline
{
    private readonly RecastGroupSnapshot[] _previous = new RecastGroupSnapshot[RecastAdvanceDetector.GroupCapacity];
    private bool _seeded;

    /// <summary>
    /// 喂入本帧读数。<paramref name="sequenceAdvanced"/> 为真（游戏的动作序号推进了）时返回刚被重新触发的组号，
    /// 否则返回 <see cref="RecastAdvanceDetector.NotFound"/>。首帧只播种，一律不报。
    /// </summary>
    public int Observe(ReadOnlySpan<RecastGroupSnapshot> current, bool sequenceAdvanced, int gcdGroup)
    {
        var length = Math.Min(current.Length, _previous.Length);
        if (!_seeded)
        {
            _seeded = true;
            current[..length].CopyTo(_previous);
            return RecastAdvanceDetector.NotFound;
        }

        var group = sequenceAdvanced
            ? RecastAdvanceDetector.Resolve(_previous.AsSpan(0, length), current[..length], gcdGroup)
            : RecastAdvanceDetector.NotFound;
        // 无条件推进到本帧：它是"上一帧的读数"，不是"上一次认出动作那一刻的读数"。
        current[..length].CopyTo(_previous);
        return group;
    }
}
