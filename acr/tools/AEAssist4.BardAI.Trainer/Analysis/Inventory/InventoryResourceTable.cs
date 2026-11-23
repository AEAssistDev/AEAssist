using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 库存账的资源表（只有静态事实与"谁在花它"的白名单，没有任何复唱模型）。
///
/// <para>
/// <b>为什么表里没有单层复唱</b>：上一版用 <c>min(Cap, CarriedOver + floor(elapsed / PerMs))</c>
/// 推"可达上界"，被实测打穿——<c>free</c> 第一窗后窗间 99.2 秒，模型说最多再攒 6 份，
/// 实际打出去 15 发；<c>lindwurm</c> 整场 49 发 / 390 秒，模型上限 29。根因是
/// <c>BardGaugeModel.GrantRepertoire</c> 在军神歌里给诗心时会
/// <c>_pendingRecastMs += BalladRecastReductionMs * stacks</c>，把碎心箭那一组复唱往前推，
/// 世界的复唱速率随歌与 proc 变。静态事实表推不出这个速率，硬推就得到
/// <c>spentOutside(15) &gt; carried + gained(6)</c> 这种自相矛盾的行。
/// </para>
/// <para>
/// 现在窗间涨了多少由 <see cref="WindowInventoryLedger"/> 直接数逐帧采样里的正向增量，
/// 表只负责：这一行读哪个槽位、上限多少、消耗白名单是谁、这一行能不能被咎责。
/// </para>
/// </summary>
internal static class InventoryResourceTable
{
    /// <summary>资源表（顺序固定，报告与控制台表按这个顺序打印）。</summary>
    public static IReadOnlyList<InventoryResource> All { get; } = Build();

    // 资源表：上限与消耗白名单读动作表 / 职业事实表（`BardActions` 是策略用的同一份静态事实），
    // 账里不写第二份数值。
    private static IReadOnlyList<InventoryResource> Build()
    {
        ref readonly var heartbreak = ref BardActions.Of(BardAction.HeartbreakShot);
        ref readonly var empyreal = ref BardActions.Of(BardAction.EmpyrealArrow);
        ref readonly var sidewinder = ref BardActions.Of(BardAction.Sidewinder);
        ref readonly var pitchPerfect = ref BardActions.Of(BardAction.PitchPerfect);
        ref readonly var radiantFinale = ref BardActions.Of(BardAction.RadiantFinale);
        ref readonly var caustic = ref BardActions.Of(BardAction.CausticBite);
        ref readonly var stormbite = ref BardActions.Of(BardAction.Stormbite);
        ref readonly var ironJaws = ref BardActions.Of(BardAction.IronJaws);

        return
        [
            // 碎心箭：3 层充能。单层复唱不写进表（见类型注释）。
            new InventoryResource(
                "heartbreak-shot",
                InventorySlot.HeartbreakShot,
                InventoryAccounting.Charges,
                heartbreak.MaxCharges,
                "count",
                [heartbreak.CanonicalId]),

            // 九天连箭：单层充能。
            new InventoryResource(
                "empyreal-arrow",
                InventorySlot.EmpyrealArrow,
                InventoryAccounting.Charges,
                empyreal.MaxCharges,
                "count",
                [empyreal.CanonicalId]),

            // 侧风诱导箭：单层充能。
            new InventoryResource(
                "sidewinder",
                InventorySlot.Sidewinder,
                InventoryAccounting.Charges,
                sidewinder.MaxCharges,
                "count",
                [sidewinder.CanonicalId]),

            // 诗心：上限随歌变（放浪神 3 / 军神 4 / 贤者 0），真实上限由快照给；
            // 这里声明的只是缺省值。**消费者只有绝峰箭**：`Facts` 里 pitch-perfect 一发清 4 层，
            // 而 Apex（16496）只扣 soul-voice、不消耗诗心——把它当消费者会让"诗心被花掉"多出一份。
            // 单位因此分开写：层数读量谱，消耗数发数。
            new InventoryResource(
                "pitch-perfect",
                InventorySlot.PitchPerfect,
                InventoryAccounting.ObservedOnly,
                GeneratedFacts.Gauge.RepertoireMaxWanderersMinuet,
                "casts(4 stacks)",
                [pitchPerfect.CanonicalId],
                Note: "repertoire procs are gated by the active song and a 0.8 roll; "
                + "a missing stack at the window head is not attributable to a choice "
                + "(spent/used are casts; each cast consumes 4 stacks)"),

            // 尾声：最多 3 种，没有被动恢复（一首歌给一份），只报窗头种类数。
            new InventoryResource(
                "radiant-finale-coda",
                InventorySlot.Coda,
                InventoryAccounting.Remainder,
                BardSongModel.MaxCodas,
                "count",
                [radiantFinale.CanonicalId]),

            // 两条 DoT：剩余时长 45 秒，可随时续期，时间本身不产生库存，只报窗头余量。
            new InventoryResource(
                "dot:caustic-bite",
                InventorySlot.CausticBite,
                InventoryAccounting.Remainder,
                (int)GeneratedFacts.Gauge.DotDurationMs,
                "ms",
                [caustic.CanonicalId, ironJaws.CanonicalId],
                Note: "window-head remainder only; arrived=0 means the DoT was not on the target"),

            new InventoryResource(
                "dot:stormbite",
                InventorySlot.Stormbite,
                InventoryAccounting.Remainder,
                (int)GeneratedFacts.Gauge.DotDurationMs,
                "ms",
                [stormbite.CanonicalId, ironJaws.CanonicalId],
                Note: "window-head remainder only; arrived=0 means the DoT was not on the target"),
        ];
    }
}
