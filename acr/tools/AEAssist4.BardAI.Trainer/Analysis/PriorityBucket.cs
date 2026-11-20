using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// S3 的状态桶：只由 <see cref="PlannerState"/> 的可见字段算出，不读世界私有状态。
///
/// <para>
/// 九个维度：战歌（4）× 灵魂之声档（4）× 诗心档（4）× 鹰眼/弹幕 proc（2）× DoT 剩余档（4）×
/// 自身增伤（2）× 爆发窗档（3）× 目标数档（3）× weave 位档（3）= 27648 个可能的键。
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
/// **为什么爆发窗只有三档而不是"窗外 / 窗前一拍 / 窗内"**：<see cref="PlannerState"/> 只有电平位
/// <see cref="PlannerState.InBurstWindow"/>，没有"窗还剩多久"或"下一窗何时开"的读数
/// （`BurstCycleMs` 是间隔，不是锚点；`TimelineEvents` 里也没有爆发窗这类事件）。
/// 从可见字段算不出"窗前一拍"，硬造一个近似只会让桶键看起来更细而没有信息量。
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
internal readonly record struct PriorityBucket(
    BardSong Song,
    int SoulVoiceTier,
    int RepertoireTier,
    bool Proc,
    int DotTier,
    bool SelfBuff,
    int BurstTier,
    int EnemyTier,
    int WeaveTier)
{
    /// <summary>表里最多保留几行（桶数上限）；超出的新桶直接拒绝，不许静默截断。</summary>
    public const int MaxBuckets = 2000;

    /// <summary>九个维度全展开的键空间（27648）；表只留走过的桶。</summary>
    public const int SpaceSize = 4 * 4 * 4 * 2 * 4 * 2 * 3 * 3 * 3;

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
    /// 稳定的桶键：`s{song}-v{soul}-r{rep}-p{proc}-d{dot}-f{self}-b{burst}-e{enemy}-w{weave}`，
    /// 全部十进制、无地区依赖。
    /// </summary>
    public string Key => FormattableString.Invariant(
        $"s{(int)Song}-v{SoulVoiceTier}-r{RepertoireTier}-p{(Proc ? 1 : 0)}-d{DotTier}-f{(SelfBuff ? 1 : 0)}-b{BurstTier}-e{EnemyTier}-w{WeaveTier}");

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
            WeaveTierOf(state.WeaveSlotsAvailable, state.WeaveCapacityKnown));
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
