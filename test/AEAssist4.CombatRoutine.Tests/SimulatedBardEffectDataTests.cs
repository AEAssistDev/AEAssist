using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 诗人技能效果数据相关测试（量谱与 120 秒推演变更 Task 5）。
//
// 与上面两组的分工：那两组验**机制**（世界照着声明怎么改），这一组验**内容**（表里到底声明了什么）。
// 内容错了要在声明这一层红，而不是等推演出一个怪读数才红——所以半数组用表驱动断言直接查表，
// 另半数跑一遍世界，钉"声明真的接通了施加链路"。
public class SimulatedBardEffectDataTests
{
    // ── 表驱动：声明本身 ─────────────────────────────────────────────

    // 每一行都对着客户端状态表核过（状态 id 在 `src/AEAssist.ACR.BardAI/Valuation/BardActions.cs` 的 `Defs` 里也有同值声明）。
    // 只声明 **ACR 真的会读**的那些状态（`HasOwnedStatus` / `OwnedStatusRemaining`）——
    // 声明一个没人读的状态是给后人制造"这条为什么在这"的疑问。
    [Theory]
    // 自身 buff：爆发窗口那一组（窗口由 Raging Strikes 在身推出来，见 `BardBurst.Tier`）
    [InlineData(101u, 125u)]     // raging-strikes → Raging Strikes
    [InlineData(118u, 141u)]     // battle-voice → Battle Voice
    // 自身 buff：proc 那一组（四条读取规则各读一个）
    [InlineData(97u, 3861u)]     // heavy-shot → HawksEye（20%，用"每第 5 次"近似）
    [InlineData(106u, 3861u)]    // quick-nock → HawksEye（20%，用"每第 5 次"近似）
    [InlineData(16495u, 3861u)]  // burst-shot → HawksEye（35% 用"每第 3 次"近似）
    [InlineData(25783u, 3861u)]  // ladonsbite → HawksEye（35%）
    [InlineData(7406u, 3861u)]   // caustic-bite → HawksEye（Bite Mastery II @76，35%）
    [InlineData(7407u, 3861u)]   // stormbite → HawksEye（Bite Mastery II @76，35%）
    [InlineData(3560u, 3861u)]   // iron-jaws → HawksEye（Bite Mastery II @76，35%）
    [InlineData(107u, 128u)]     // barrage → Barrage（BardBurst.Tier 与"3 段"读它）
    [InlineData(107u, 3862u)]    // barrage → Resonant Arrow Ready
    [InlineData(25785u, 2964u)]  // radiant-finale → Radiant Finale（伤害提高，按尾声种类数分层）
    // 三首战歌的团辅状态（挂在队友身上；模拟器把它们也挂在自己身上，伤害/发动率修正读它们）
    [InlineData(114u, 2217u)]    // mages-ballad → Mage's Ballad（伤害 +1%）
    [InlineData(116u, 2218u)]    // armys-paeon → Army's Paeon（直击率 +3%）
    [InlineData(3559u, 2216u)]   // wanderers-minuet → The Wanderer's Minuet（暴击率 +2%）
    [InlineData(25785u, 3863u)]  // radiant-finale → Radiant Encore Ready
    [InlineData(16496u, 2692u)]  // apex-arrow → Blast Arrow Ready（带条件，见下一条用例）
    // 目标 DoT：等级替换的两侧各有自己的状态 id，两条都要在（毒系读 1200/124，风系读 1201/129）
    [InlineData(100u, 124u)]     // venomous-bite（低级形态）
    [InlineData(7406u, 1200u)]   // caustic-bite
    [InlineData(113u, 129u)]     // windbite（低级形态）
    [InlineData(7407u, 1201u)]   // stormbite
    public void BardDefaultsDeclareTheStatusesTheRulesRead(uint actionId, uint statusId)
        => Assert.Contains(Spec(actionId).AppliedStatuses ?? [], status => status.StatusId == statusId);

    // 纷乱箭的状态本身：**10 秒**（客户端说明原文，不是统一口径那条 30 秒），挂在**自己**身上。
    // 时长写错会让整段爆发都挂着纷乱箭（每一次单体武器技能都 3 段）；挂载方写错会让 ACR 读不到它。
    [Fact]
    public void BarrageGrantsItsOwnStatusForTenSecondsOnSelf()
    {
        var status = Assert.Single(Spec(107).AppliedStatuses!, entry => entry.StatusId == 128);
        Assert.Equal(10_000, status.DurationMs);
        Assert.Equal(SimulatedStatusSide.Self, status.Side);
    }

    // 鹰眼 proc 在真机上是 35% 的概率，而且挂在自己身上——
    // 这两条任一写错都会让 proc 环静默失效（ACR 读不到，`--combat-run` 只是少一个动作种）。
    // R1.2 起这里发的是**概率**（`ProcPermille`），不再是"每第 3 次"的确定性近似。
    [Fact]
    public void BurstShotProcsHawksEyeOnAProbabilityShareOnSelf()
    {
        var status = Assert.Single(Spec(16495).AppliedStatuses!, entry => entry.StatusId == 3861);
        Assert.Equal(350, status.ProcPermille);
        Assert.Equal(SimulatedStatusSide.Self, status.Side);
        Assert.Equal(30_000, status.DurationMs);
    }

    // 消耗：proc 打出去就吃掉。不消耗的话循环会在 proc 存续期里反复重打同一发——
    // 辉煌箭能连打十几发、共鸣箭/返场余音/爆破箭同样，而伤害账面只会"更大"，没有任何东西会红。
    [Theory]
    [InlineData(7409u, new[] { 3861u, 128u })]   // refulgent-arrow：鹰眼 + 纷乱箭
    [InlineData(16494u, new[] { 3861u, 128u })]  // shadowbite：鹰眼 + 纷乱箭
    [InlineData(25784u, new[] { 2692u })]        // blast-arrow：Blast Arrow Ready
    [InlineData(36976u, new[] { 3862u })]        // resonant-arrow：Resonant Arrow Ready
    [InlineData(36977u, new[] { 3863u })]        // radiant-encore：Radiant Encore Ready
    public void ProcConsumersDeclareWhatTheyEat(uint actionId, uint[] consumed)
    {
        Assert.Equal(consumed.Order().ToArray(), Spec(actionId).ConsumedStatuses!.Order().ToArray());
    }

    // 光明神的最终乐章：按尾声种类数给 2964/3863 的**层数**、清空尾声，且至少要 1 种尾声才可发动。
    // 层数不写死 1 是关键：伤害 +2%/层、返场余音 700/800/1100 都从它来。
    [Fact]
    public void RadiantFinaleConsumesCodasAndStacksThemIntoItsStatuses()
    {
        var spec = Spec(25785);
        Assert.Contains(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.CodaCount, 1), spec.Preconditions!);
        Assert.Contains(spec.GaugeEffects!, effect => effect.Kind == SimulatedGaugeEffectKind.ClearCodas);

        var finale = Assert.Single(spec.AppliedStatuses!, entry => entry.StatusId == 2964);
        Assert.Equal(20_000, finale.DurationMs);
        Assert.Equal(SimulatedGaugeField.CodaCount, finale.StacksFromGauge);
        Assert.Equal(SimulatedStatusSide.Self, finale.Side);

        var encore = Assert.Single(spec.AppliedStatuses!, entry => entry.StatusId == 3863);
        Assert.Equal(30_000, encore.DurationMs);
        Assert.Equal(SimulatedGaugeField.CodaCount, encore.StacksFromGauge);
        Assert.Equal(SimulatedStatusSide.Self, encore.Side);
    }

    // 发动率增益的数据（客户端说明原文）：放浪神 2216 +2% 暴击、军神 2218 +3% 直击、战斗之声 141 +20% 直击。
    [Fact]
    public void BardRateModifiersCarryTheSourcedBonuses()
    {
        Assert.Contains(SimulatedActionSpecs.BardRateModifiers, modifier =>
            modifier.Condition == SimulatedSkillCondition.OwnsStatus(2216)
            && modifier.CriticalHitRateBonus == 0.02);
        Assert.Contains(SimulatedActionSpecs.BardRateModifiers, modifier =>
            modifier.Condition == SimulatedSkillCondition.OwnsStatus(2218)
            && modifier.DirectHitRateBonus == 0.03);
        Assert.Contains(SimulatedActionSpecs.BardRateModifiers, modifier =>
            modifier.Condition == SimulatedSkillCondition.OwnsStatus(141)
            && modifier.DirectHitRateBonus == 0.20);
    }

    // Iron Jaws 一次声明两条，但两条都是 `RefreshOnly`：真机上它**只续已经存在的那条**，
    // 没有的 DoT 不铺（`SimulatedAppliedStatus.RefreshOnly`、设计文档 §29.5）。
    // `GcdDotRules.IronJawsRefreshDue` 要求毒与风同时在身才选它，所以两条必须一起声明——
    // 只声明一条的话它会被选中却只刷一条，另一条照常留在窗口里，下一发还是 Iron Jaws。
    [Fact]
    public void IronJawsRefreshesBothDots()
    {
        var statuses = Spec(3560).AppliedStatuses;
        Assert.NotNull(statuses);
        var dots = statuses!.Where(status => status.StatusId is 1200 or 1201).Select(status => status.StatusId).Order().ToArray();
        Assert.Equal([1200u, 1201u], dots);
        // 少了这一条就会回到"无 DoT 时白送两条 45 秒 DoT"的训练口径（策略把它当起手，真机纯亏）。
        Assert.All(statuses!.Where(status => status.StatusId is 1200 or 1201),
            status => Assert.True(status.RefreshOnly, $"iron-jaws 的 {status.StatusId} 必须是 RefreshOnly。"));
        // 另外带 35% 鹰眼（Bite Mastery II @76）：它不是刷新用的 DoT，不该出现在 DoT 那一对里。
        Assert.Contains(statuses!, status => status.StatusId == 3861 && status.ProcPermille == 350);
    }

    // Blast Arrow Ready 只在灵魂之声够高时才授予（真机口径）。这条是"效果可带条件"的**唯一**现有消费者，
    // 条件被删掉的话它照样能挂上普通 buff，任何别的东西都不会红。
    [Fact]
    public void BlastArrowReadyIsConditionalOnSoulVoice()
    {
        var status = Assert.Single(Spec(16496).AppliedStatuses!, entry => entry.StatusId == 2692);
        Assert.Equal(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80), status.Condition);
    }

    // 三首歌各设自己的歌，时长一律 45 秒（`BardSongs.MaxSongLengthMs`）：ACR 的换歌判据按这个上限
    // 算窗口（`OgcdSongRules.AdvanceSongCycle`），声明别的值会让换歌时机整体错位。
    [Theory]
    [InlineData(114u, BardSong.MagesBallad)]          // mages-ballad
    [InlineData(116u, BardSong.ArmysPaeon)]           // armys-paeon
    [InlineData(3559u, BardSong.WanderersMinuet)]     // wanderers-minuet
    public void EachSongActionSetsItsOwnSongForFortyFiveSeconds(uint actionId, BardSong song)
    {
        var effect = Assert.Single(Spec(actionId).GaugeEffects!, entry => entry.Kind == SimulatedGaugeEffectKind.Set);
        Assert.Equal(SimulatedGaugeField.ActiveSong, effect.Field);
        Assert.Equal((int)song, effect.Value);
        Assert.Equal(45_000, effect.DurationMs);
    }

    // Apex Arrow 消耗整条灵魂之声；Blast Arrow **不**消耗（真机上它不消耗灵魂之声）。
    // 后面那条是本变更明确记为"不给它声明效果"的一处，写成断言免得下次有人顺手补上。
    [Fact]
    public void ApexArrowSpendsSoulVoiceAndBlastArrowDoesNot()
    {
        var apex = Assert.Single(Spec(16496).GaugeEffects!, entry => entry.Kind == SimulatedGaugeEffectKind.Add);
        Assert.Equal(-100, apex.Delta);
        Assert.Null(Spec(25784).GaugeEffects);
    }

    // 灵魂之声**没有**按 GCD 的累积规则（官方 Soul Voice 特性 7.5："+5 each time Repertoire is granted"）。
    // 加一条"歌里每 GCD +5"会把灵魂之声双记一份——诗心的 +5 在 `BardGaugeModel.GrantRepertoire` 里。
    [Fact]
    public void TheBardDefaultsDeclareNoPerGcdSoulVoiceRule()
    {
        Assert.Empty(SimulatedActionSpecs.BardGaugeRules);
    }

    // ── 跑一遍世界：声明真的接通了链路 ───────────────────────────────

    // **自身 buff 一律提交给玩家自己**（`ForObjectId(PlayerObjectId)`）：世界把状态挂到解析出来的那个目标身上，
    // 提交给 7 的话 HawksEye 会挂在训练假人上，而 ACR 的 `HasOwnedStatus` 读的是"挂在自己身上、施加者也是自己"
    // ——链路上没错，是这条测试得照真实意图提交。目标 DoT 那几条反之（见下一条用例）。
    // 鹰眼的低等级来源是**重射**（官方词条：20% 概率），不是直线射击——直线射击只消费它。
    // R1.2 起按真概率采样（`ProcPermille = 200`），不再走"每第 5 次"的确定性节拍：
    // 这条用例只钉住"20% 这个数是 200‰ 且真的参与采样"，命中图案的统计门在
    // `SimulatedCombatWorldTests.HawksEyeProcIsSampledNotScheduledOnEveryThirdUse` 里。
    [Fact]
    public void HeavyShotSamplesHawksEyeAtTwentyPercent()
    {
        var world = BardWorld();
        // 70 级起 98 解析成 7409（替换边）；重射是 1 级形态，76 级起解析成 burst-shot。
        world.SetPlayerLevel(69);

        var applied = SimulatedActionSpecs.BardDefaults.Single(spec => spec.ActionId == 97).AppliedStatuses;
        Assert.NotNull(applied);
        var status = applied.Single(entry => entry.StatusId == 3861);
        Assert.Equal(200, status.ProcPermille);

        // 连打 20 发：20 × 0.2 = 4，±3 是 ±1.7σ。既防"永远不给"，也防"每次必给"。
        //
        // **数的是"施加/刷新"事件而不是"当前挂着"**：鹰眼持续 30 秒，挂上之后后面每一发都在
        // 同一个窗口里，"当前挂着"会把一次命中数成十几次。
        world.EnableStatusTimeline();
        for (var use = 0; use < 20; use++)
        {
            Assert.True(world.TryUseAction(97, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);
            // 自身 buff 不许挂到木桩身上（提交的目标就是玩家自己）。
            Assert.False(OwnsStatus(world, 7, 3861));
            world.Advance(2_500);
        }

        var grants = 0;
        foreach (var entry in world.StatusTimeline)
        {
            if (entry.StatusId == 3861 && entry.TargetObjectId == PlayerObjectId
                && entry.Change != DiagnosticStatusChange.Removed)
                grants++;
        }

        Assert.InRange(grants, 1, 7);
    }

    // 等级替换边：真机探针的 `resolvedId` 是 7409（70 级起 straight-shot 解析成 refulgent-arrow）。
    // 这条同时钉住"低级形态必须还在表里"——70 以下解析要停在 98。
    [Fact]
    public void StraightShotResolvesToRefulgentArrowAtSeventy()
    {
        var world = BardWorld();
        Assert.Equal(7409u, world.CheckActionChange(98));
        world.SetPlayerLevel(69);
        Assert.Equal(98u, world.CheckActionChange(98));
    }

    // 90 级下 100 解析成 caustic-bite（7406），所以声明落在升级形态上；这里断言的是**解析之后**的形态
    // 真的把 DoT 挂到了**目标**身上（挂到自己身上的话 ACR 的 `OwnedStatusRemaining` 读不到，DoT 规则会反复重打）。
    [Fact]
    public void CausticBitePutsItsDotOnTheTarget()
    {
        var world = BardWorld();
        Assert.True(world.TryUseAction(100, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.True(OwnsStatus(world, 7, 1200));
        Assert.False(OwnsStatus(world, PlayerObjectId, 1200));
    }

    [Fact]
    public void RagingStrikesOpensTheBurstWindow()
    {
        var world = BardWorld();
        Assert.True(world.TryUseAction(101, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);
        Assert.True(OwnsStatus(world, PlayerObjectId, 125));
    }

    // 同一条动作、两种量谱：灵魂之声够就授予 Blast Arrow Ready，不够就不授予——而动作本身照打
    //（它自己的可用性前提是 ≥ 20，那是另一回事）。
    //
    // 这条同时钉住**施加顺序**：Apex Arrow 自己会把灵魂之声打掉（`AddSoulVoice(-100)`），而那条状态的条件是
    // "灵魂之声 ≥ 80"。量谱效果必须先于状态施加，否则条件读到的永远是打完之后的 0，永远不成立。
    //
    // 提交给玩家自己（`PlayerObjectId`）：状态挂到解析出来的那个目标身上，而这是自身 buff。
    // 世界对"解析出来是自己"这一支不判射程（自己无所谓远近），所以这里不必铺训练假人。
    [Fact]
    public void ApexArrowGrantsBlastArrowReadyOnlyAtHighSoulVoice()
    {
        var world = BardWorld();
        world.SetGauge(LowSoulVoiceGauge);                   // 灵魂之声 20：够放，不够给 Blast Arrow Ready
        Assert.True(world.TryUseAction(16496, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);
        Assert.False(OwnsStatus(world, PlayerObjectId, 2692));

        var high = BardWorld();
        high.SetGauge(RichGauge);                            // 灵魂之声 90
        Assert.True(high.TryUseAction(16496, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);
        Assert.True(OwnsStatus(high, PlayerObjectId, 2692));
    }

    // 官方 Soul Voice 特性（7.5）：灵魂之声 +5 跟着**获得诗心**走，不跟着 GCD 走。
    // 这里是世界链路的那一半：全局 3 秒 DoT 判定给一层诗心时灵魂之声 +5；同一段里打的 GCD 不加。
    [Fact]
    public void ARepertoireProcAddsSoulVoiceAndAWeaponSkillDoesNot()
    {
        var world = BardWorld();
        world.SetGauge(PaeonGauge);                          // 军神 / 诗心 2 / 灵魂之声 50

        Assert.True(world.TryUseAction(16495, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);
        var afterGcd = ReadBard(world);
        Assert.Equal(2, afterGcd.Repertoire);
        Assert.Equal(50, afterGcd.SoulVoice);                // GCD 不再加灵魂之声

        world.Advance(3_000);                                // 全局 DoT 节拍：4/5 节拍里的第 1 跳命中
        var afterProc = ReadBard(world);
        Assert.Equal(3, afterProc.Repertoire);
        Assert.Equal(55, afterProc.SoulVoice);               // 50 + 5
    }

    // 贤者的叙事谣下诗心不累积层数：真机整段 `rep=0`，客户端说明里它的诗心效果是
    // "碎心箭/死亡箭雨的复唱时间缩短 7.5 秒"（即时生效），不是 Pitch Perfect 的档数。
    // 灵魂之声不受影响：贤者歌的判定同样算"获得诗心"（+5）。
    [Fact]
    public void MagesBalladDoesNotAccumulateRepertoireFromWeaponSkills()
    {
        var world = BardWorld();
        world.SetGauge(MagesBalladGauge);                    // 贤者 / 诗心 2 / 灵魂之声 50

        Assert.True(world.TryUseAction(16495, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(PlayerObjectId)).Succeeded);

        var bard = ReadBard(world);
        Assert.Equal(2, bard.Repertoire);
        Assert.Equal(50, bard.SoulVoice);                    // 武器技能不再加灵魂之声
    }

    // ── 夹具与 helper ────────────────────────────────────────────────

    private const ulong PlayerObjectId = 1;

    private static readonly JobGaugePayload NoSongGauge =
        new(JobGaugeKind.Bard, 1, default(BardGauge));

    // 诗心 2 / 灵魂之声 50 的一首在唱的歌：与世界的 `DefaultGauge` 逐字段不同（那边是 30_000 / 诗心 2 / 灵魂之声 80），
    // 于是断言分得出"这里铺过"与"读到的是默认那份"。
    private static readonly JobGaugePayload MagesBalladGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.MagesBallad, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));

    private static readonly JobGaugePayload PaeonGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.ArmysPaeon, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));

    private static readonly JobGaugePayload LowSoulVoiceGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 20,
            BardCoda.None, BardCoda.None, BardCoda.None));

    private static readonly JobGaugePayload RichGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 1, 90,
            BardCoda.None, BardCoda.None, BardCoda.None));

    // 一整套环境表 + 那两条累积规则 + 一个可打的目标，等级 90（升级形态全部解锁）。
    private static SimulatedCombatWorld BardWorld()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(90);
        world.DeclareRange(SimulatedActionSpecs.BardDefaults);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        world.SetEntities([Dummy(7)]);
        return world;
    }

    private static SimulatedActionSpec Spec(uint actionId) =>
        SimulatedActionSpecs.BardDefaults.First(spec => spec.ActionId == actionId);

    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");

    private static bool OwnsStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
        if (!world.TryCopyStatuses(buffer, out var count)) return false;
        for (var index = 0; index < count; index++)
            if (buffer[index].TargetObjectId == targetObjectId && buffer[index].StatusId == statusId)
                return true;
        return false;
    }

    private static BardGauge ReadBard(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.NotNull(gauge.Bard);
        return gauge.Bard!.Value;
    }
}
