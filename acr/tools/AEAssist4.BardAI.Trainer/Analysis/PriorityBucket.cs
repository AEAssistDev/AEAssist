using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// S3 的状态桶：只由 <see cref="PlannerState"/> 的可见字段算出，不读世界私有状态。
///
/// <para>
/// 十个维度：战歌（4）× 灵魂之声档（4）× 诗心档（4）× 鹰眼/弹幕 proc（2）× DoT 剩余档（4）×
/// 自身增伤（2）× 爆发窗档（3）× 目标数档（3）× weave 位档（3）× 窗距离档（5）= 138240 个可能的键。
/// 表只保留回放里**真的走过的桶**，并硬上限 <see cref="MaxBuckets"/> 行 —— 所以"键空间多大"与
/// "表多大"是两件事：前者决定两个决策会不会被并成一个桶，后者保护产物不膨胀。
/// </para>
/// <para>
/// 后三个维度是判负复盘之后加的（原版只有前六个、1536 桶）：`EnemyCount` 决定 AoE 动作（直线
/// 光辉箭）在不在候选域，`WeaveSlotsAvailable` 决定这一格能不能塞能力技，爆发窗档把原来
/// "`InBurstWindow &amp;&amp; BurstWindowKnown` 合成一位"改成三档——`BurstWindowKnown` 为假时原来
/// 会被读成"窗外"，那其实是**没声明**，与"声明了窗外"是两种不同的知识状态。
/// </para>
/// <para>
/// **窗距离档（第十维）**：`PlannerState.NextBurstInMs` 给出"距下一个爆发窗起点还有多少毫秒"，
/// 于是"窗前一拍扣住"与"离窗还很远"终于能分桶。原版只有电平位 `InBurstWindow`，
/// 窗前 0.5 秒与窗前 20 秒落到同一个桶里，学习期也就学不出"现在该攒"。档位切成
/// 窗内 / ≤1 GCD / ≤3 GCD / &gt;3 GCD / 不可知五档，边界用**当帧 GCD 时长**
/// （`PlannerState.GcdDurationMs`，没有读数时退回 <see cref="DefaultGcdMs"/>）——
/// 用当帧时长而不是固定的 2.5 s，是因为"窗前一拍"在加速装下的毫秒数本来就不同。
/// </para>
/// <para>
/// 世界侧的**队伍支援窗**（`SimulatedPartySpec` 的 15 % 乘区）同样不进 <see cref="PlannerState"/>：
/// 它与"自身增伤在身"、"时间轴声明的爆发窗"合起来用，是本仓能给的最接近的可见代理。
/// </para>
/// </summary>
/// <param name="Song">当前战歌（<see cref="BardSong"/>）。</param>
/// <param name="SoulVoiceTier">灵魂之声档：0 = 0，1 = 1–39，2 = 40–79，3 = 80–100。</param>
/// <param name="RepertoireTier">诗心档：0 / 1 / 2 / ≥3。</param>
/// <param name="Proc">鹰眼或弹幕 proc 是否在身。</param>
/// <param name="DotTier">两条 DoT 里更差的那档：0 = 断，1 = &lt;7 s，2 = 7–20 s，3 = &gt;20 s。</param>
/// <param name="SelfBuff">自身增伤状态是否在身（125 / 141 / 2216 / 2217 / 2218 / 2964 任一）。</param>
/// <param name="BurstTier">爆发窗档：0 = 已声明在窗外，1 = 已声明在窗内，2 = 没有声明（不可知）。</param>
/// <param name="EnemyTier">目标数档：0 = 1 个，1 = 2 个，2 = ≥3 个（只数 `IsUsed` 的敌人）。</param>
/// <param name="WeaveTier">weave 位档：0 = 0 格，1 = 1 格，2 = ≥2 格或宿主没报读数。</param>
/// <param name="BurstDistanceTier">
/// 窗距离档：0 = 已在窗内，1 = 距下一窗起点 ≤1 GCD，2 = ≤3 GCD，3 = &gt;3 GCD，4 = 不可知
/// （没声明爆发时段，或声明里再没有未来窗）。
/// </param>
internal readonly record struct PriorityBucket(
    BardSong Song,
    int SoulVoiceTier,
    int RepertoireTier,
    bool Proc,
    int DotTier,
    bool SelfBuff,
    int BurstTier,
    int EnemyTier,
    int WeaveTier,
    int BurstDistanceTier)
{
    /// <summary>表里最多保留几行（桶数上限）；超出的新桶直接拒绝，不许静默截断。</summary>
    public const int MaxBuckets = 2000;

    /// <summary>十个维度全展开的键空间（138240）；表只留走过的桶。</summary>
    public const int SpaceSize = 4 * 4 * 4 * 2 * 4 * 2 * 3 * 3 * 3 * 5;

    /// <summary>窗距离档的档数（0–4）。</summary>
    public const int BurstDistanceTierCount = 5;

    /// <summary>没有 `GcdDurationMs` 读数时的兜底 GCD 时长（毫秒）：按 2.5 s 基础 GCD 切"一拍"。</summary>
    public const long DefaultGcdMs = 2_500;

    /// <summary>DoT 剩余"该补了"的界线。</summary>
    public const long DotShortMs = 7_000;

    /// <summary>DoT 剩余"还新鲜"的界线。</summary>
    public const long DotFreshMs = 20_000;

    /// <summary>自身增伤状态（Raging Strikes / Battle Voice / 战歌三档 / Radiant Finale）。</summary>
    public static readonly uint[] DamageBuffStatusIds = [125, 141, 2216, 2217, 2218, 2964];

    // proc 状态：鹰眼与弹幕给的替代技窗口。两者任一在身，GCD 车道就优先打辉煌箭。
    private const uint HawksEyeStatusId = 3861;
    private const uint BarrageStatusId = 128;

    // 两条 DoT 的状态 id（世界把 DoT 记在状态 id 上，不记动作 id）。
    private const uint CausticStatusId = 1200;
    private const uint StormbiteStatusId = 1201;

    /// <summary>
    /// 稳定的桶键：`s{song}-v{soul}-r{rep}-p{proc}-d{dot}-f{self}-b{burst}-e{enemy}-w{weave}-n{distance}`，
    /// 全部十进制、无地区依赖。`-n` 段是窗距离档，末尾追加是为了让旧键仍是新键的**前缀**
    /// （报告与人工比对时更容易看出"同一条决策多了哪一维"）。
    /// </summary>
    public string Key => FormattableString.Invariant(
        $"s{(int)Song}-v{SoulVoiceTier}-r{RepertoireTier}-p{(Proc ? 1 : 0)}-d{DotTier}-f{(SelfBuff ? 1 : 0)}-b{BurstTier}-e{EnemyTier}-w{WeaveTier}-n{BurstDistanceTier}");

    /// <summary>灵魂之声档。</summary>
    public static int SoulVoiceTierOf(int soulVoice) => soulVoice <= 0 ? 0 : soulVoice < 40 ? 1 : soulVoice < 80 ? 2 : 3;

    /// <summary>诗心档。</summary>
    public static int RepertoireTierOf(int repertoire) => repertoire <= 0 ? 0 : repertoire == 1 ? 1 : repertoire == 2 ? 2 : 3;

    /// <summary>两条 DoT 剩余（毫秒）取更差的那一档。</summary>
    public static int DotTierOf(long causticRemainingMs, long stormbiteRemainingMs) =>
        Math.Min(DotTierOf(causticRemainingMs), DotTierOf(stormbiteRemainingMs));

    /// <summary>DoT 剩余档：0 = 断，1 = &lt;7 s，2 = 7–20 s，3 = &gt;20 s。</summary>
    public static int DotTierOf(long remainingMs) =>
        remainingMs <= 0 ? 0 : remainingMs < DotShortMs ? 1 : remainingMs < DotFreshMs ? 2 : 3;

    /// <summary>爆发窗档：0 = 已声明在窗外，1 = 已声明在窗内，2 = 没有声明。</summary>
    public static int BurstTierOf(bool inBurstWindow, bool known) => !known ? 2 : inBurstWindow ? 1 : 0;

    /// <summary>目标数档：0 = 1 个，1 = 2 个，2 = ≥3 个。</summary>
    public static int EnemyTierOf(int usedEnemies) => usedEnemies <= 1 ? 0 : usedEnemies == 2 ? 1 : 2;

    /// <summary>weave 位档：0 = 0 格，1 = 1 格，2 = ≥2 格或没有读数（"没报"按"不拦"读，与内核同一极性）。</summary>
    public static int WeaveTierOf(int slots, bool known) => !known ? 2 : slots <= 0 ? 0 : slots == 1 ? 1 : 2;

    /// <summary>
    /// 窗距离档：0 = 已在窗内，1 = 距下一窗起点 ≤1 GCD，2 = ≤3 GCD，3 = &gt;3 GCD，
    /// 4 = 不可知（没声明爆发时段，或声明里再没有未来窗）。
    ///
    /// <para>
    /// 边界用**当帧 GCD 时长**（`PlannerState.GcdDurationMs`），没有读数时退回
    /// <see cref="DefaultGcdMs"/>：加速装下一拍不是 2.5 s，而"窗前一拍"这个学习的对象
    /// 就是"还差不到一拍"，用固定 2.5 s 会把它切错。
    /// </para>
    /// <para>
    /// 窗内的读数恒为 0（见 `PlannerState.NextBurstInMs`），所以 `distanceMs == 0` 直接落 0 档；
    /// `-1` 落 4 档——注意"已知但再没有未来窗"也是 `-1`，它与"没声明"在这一维同档：
    /// 两者的共同点是"等不到窗"，对"现在该不该攒"是同一个答案。
    /// </para>
    /// </summary>
    public static int BurstDistanceTierOf(bool inBurstWindow, bool known, long nextBurstInMs, long gcdDurationMs)
    {
        // 窗内优先级最高：即便投影把它写成 0、GCD 读数缺失，也仍然"已经可以放"。
        if (inBurstWindow && known)
            return 0;
        if (!known || nextBurstInMs < 0)
            return 4;

        var gcdMs = gcdDurationMs > 0 ? gcdDurationMs : DefaultGcdMs;
        return nextBurstInMs <= gcdMs ? 1 : nextBurstInMs <= 3 * gcdMs ? 2 : 3;
    }

    /// <summary>
    /// 从桶键里读回窗距离档（报告按档数桶用）；键里没有这一段或格式不对时返回
    /// <see cref="BurstDistanceTierCount"/>（表示"没有这一维"，不冒充任何一档）。
    /// </summary>
    public static int BurstDistanceTierOfKey(string key)
    {
        var marker = key.LastIndexOf("-n", StringComparison.Ordinal);
        if (marker < 0)
            return BurstDistanceTierCount;

        return int.TryParse(key.AsSpan(marker + 2), out var tier) && tier >= 0 && tier < BurstDistanceTierCount
            ? tier
            : BurstDistanceTierCount;
    }

    /// <summary>窗距离档的短标签（报告用；档位与 <see cref="BurstDistanceTierOf"/> 一致）。</summary>
    public static string BurstDistanceTierLabel(int tier) => tier switch
    {
        0 => "inside",
        1 => "le1gcd",
        2 => "le3gcd",
        3 => "gt3gcd",
        _ => "unknown",
    };

    /// <summary>从当帧投影状态算桶。</summary>
    public static PriorityBucket Of(in PlannerState state)
    {
        var song = state.TryGetGauge(PlanGaugeField.ActiveSong, out var activeSong) ? activeSong : 0;
        var soulVoice = state.TryGetGauge(PlanGaugeField.SoulVoice, out var voice) ? voice : 0;
        var repertoire = state.TryGetGauge(PlanGaugeField.Repertoire, out var stacks) ? stacks : 0;

        var proc = false;
        var selfBuff = false;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsActiveAt(state.NowMs))
                continue;

            if (slot.StatusId is HawksEyeStatusId or BarrageStatusId)
                proc = true;
            else if (Array.IndexOf(DamageBuffStatusIds, slot.StatusId) >= 0)
                selfBuff = true;
        }

        var (causticRemainingMs, stormbiteRemainingMs) = DotRemainingOf(in state);

        return new PriorityBucket(
            (BardSong)song,
            SoulVoiceTierOf(soulVoice),
            RepertoireTierOf(repertoire),
            proc,
            DotTierOf(causticRemainingMs, stormbiteRemainingMs),
            selfBuff,
            BurstTierOf(state.InBurstWindow, state.BurstWindowKnown),
            EnemyTierOf(UsedEnemyCount(in state)),
            WeaveTierOf(state.WeaveSlotsAvailable, state.WeaveCapacityKnown),
            BurstDistanceTierOf(
                state.InBurstWindow,
                state.BurstWindowKnown,
                state.NextBurstInMs,
                state.GcdDurationMs));
    }

    // 只数 `IsUsed` 的敌人：宿主把槽位预留出来但没用的那些不算目标，
    // 否则"三目标"会把预拉槽位也数进去，桶与真实 AoE 判断脱节。
    private static int UsedEnemyCount(in PlannerState state)
    {
        var count = 0;
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].IsUsed)
                count++;
        }

        return count;
    }

    // DoT 剩余只看主目标（第一个已用敌人）：额外宿主不参与"剩余档"，与 S2 状态表同一条口径。
    private static (long CausticMs, long StormbiteMs) DotRemainingOf(in PlannerState state)
    {
        var causticRemainingMs = 0L;
        var stormbiteRemainingMs = 0L;
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            var enemy = state.Enemies[enemyIndex];
            if (!enemy.IsUsed)
                continue;

            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = enemy.Statuses[slotIndex];
                if (!slot.IsActiveAt(state.NowMs))
                    continue;

                var remainingMs = Math.Max(0L, slot.RemainingAtMs(state.NowMs));
                if (slot.StatusId == CausticStatusId)
                    causticRemainingMs = Math.Max(causticRemainingMs, remainingMs);
                else if (slot.StatusId == StormbiteStatusId)
                    stormbiteRemainingMs = Math.Max(stormbiteRemainingMs, remainingMs);
            }

            break;
        }

        return (causticRemainingMs, stormbiteRemainingMs);
    }
}
