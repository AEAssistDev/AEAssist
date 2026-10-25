namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 一个复唱组在某一帧的读数快照：这个组里最后一次触发它的动作 id，以及资源条已攒量（秒）。
/// 只放判"这个组刚被重新触发过吗"所需的两个字段——其余读数与这件事无关。
/// </summary>
internal readonly record struct RecastGroupSnapshot(uint ActionId, float Elapsed);

/// <summary>
/// 从"复唱组读数快照的前后差异"里判断这一帧是哪个动作被重新触发了。
/// </summary>
/// <remarks>
/// 存在的理由：游戏只给一个"玩家动作序号"（单调计数器），它只说"用了一个动作"、不说是哪个，
/// 所以必须拿复唱组反查一次真实 id。这段判据原来内联在 <see cref="MemApiAction"/> 里、只认
/// `ActionId` 变了，于是**同一个动作在同一个组里连续两发**永远认不出来（值一字不变）——
/// 后果不是"少报一条日志"，而是那一发 attempt 挂满 3000ms 才超时，期间它把 GCD lane / oGCD lane
/// 关死、把 plan 卡在同一步、把整帧停掉（2026-10-17 真机故障的根因）。
/// 抽成纯函数是为了让这条判据能被直接驱动：它只吃两份快照，不碰 FFXIVClientStructs。
/// </remarks>
internal static class RecastAdvanceDetector
{
    /// <summary>复唱组的组数上限（`ActionManager` 那张定长表的长度）。</summary>
    public const int GroupCapacity = 80;

    /// <summary>没有可判定的组（宁可不报）。</summary>
    public const int NotFound = -1;

    // 两级证据的强度。ActionId 变了是最specific的证据；同一动作又打了一发只能靠资源条回退推断。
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

        // 其余组分两轮：先把"换了动作"的组找出来，找不到再退到"同一动作又打了一发"。
        // 分级而不是一起比，是因为资源条回退还有第二个成因——游戏自己重置某个冷却
        // （诗人这边就是贤者的叙事谣用诗心重置伶牙俐齿/血腥射击那一族）。那种重置没有动作被用掉，
        // 拿它当证据会认出一个没发生的动作；而"换了动作"不会被这种重置触发，所以它优先。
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
        // 同一个动作又打了一发：ActionId 一字不变，只有资源条被拉回去
        // （GCD 清零、充能技扣掉一整层，见 MemApi/AGENTS.md 的"充能与复唱组"）。
        // 组闲置时资源条只增不减，所以这一格不会把"什么都没发生"读成一次触发。
        return now.Elapsed < previous[group].Elapsed - RetriggerEpsilonSeconds ? SignalElapsedDrop : SignalNone;
    }
}

/// <summary>
/// 复唱组读数基线：持有"**上一帧**观测到的各组读数"，并在游戏的动作序号推进的那一帧回答
/// "是哪个组刚被重新触发"（判据本体是 <see cref="RecastAdvanceDetector"/>，这里只管基线换 generation）。
/// </summary>
/// <remarks>
/// **换基线的规则只有一条：每一帧都换。** 这条规则值得单独一个类型，是因为 2026-10-17 真机上剩下的那一类
/// 超时（3 次 `burst-shot`）根因就在这里，而不在判据里：以前只在序号推进的那一帧换基线，于是"同一动作连续
/// 两发、中间没有别的动作"时，基线停在上一发刚把资源条归零那一侧（两边的 `Elapsed` 都还在"刚归零"的毫秒级
/// ——本机日志不记这两个读数，所以这里是量级示意而不是实测值），"资源条被拉回去"这条二级证据就成了掷硬币。
/// 每一帧都换，基线上停着的就是这一发落地之前的满值（一个 GCD 周期的量级），回退永远看得见。
///
/// 真机判据（2026-10-17 日志 `Log-2026101704.log`）：认得出的提交在 +10~15ms 就被确认，那 3 次认不出的
/// 也发生在自己提交之后 +10ms 且都是同一动作连发；而中间夹了一发 oGCD 的同类配对全都认得出
/// （夹在中间那发会把基线换到"这一圈已经攒了大半"那一侧）。前一条排除了"序号推进时复唱组还没更新"
/// ——按那种解释，认得出的那些不可能在 +10ms 就被确认——剩下的解释就是基线落在归零那一侧。
/// </remarks>
internal sealed class RecastGroupBaseline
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
