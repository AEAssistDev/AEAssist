using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的候选生成：目录动作 × 合法目标，过滤只用三件事——包目录、L2 的位、内核的合法性，
/// 外加少量"外部意图/存续"形状的硬门（起手期望、诗心层数、窗前短蓄、切歌时刻、DoT 到期）。
///
/// <para>
/// **不复制内核的候选域**（<c>BardPlanningKernel.CandidateActions</c> 里那七道结构门）。
/// 那些门是搜索的剪枝：窗外不交爆发、歌不到点不切、绝峰不满不交。L1 的输入是 L2 的位——
/// "该不该开爆发"已经由学习层回答了，再加一层手写门就是把同一个决定做两遍，而且两份会分叉。
/// 所以这里只问 <c>IsLegal</c>（协议与安全），再按位取舍。
/// </para>
/// <para>
/// **例外是有明确读数的那几条**：位表达不了"第几拍"（<see cref="BardOpenerGate"/>）与
/// "这一发先不打、再攒一层"（<c>BardPitchPerfectGate</c>），这两件事只能落在候选域上；
/// 切歌时刻与 DoT 到期是时间算术，不是决策。每条都在自己的类型注释里写了实测代价。
/// </para>
/// <para>
/// 目标枚举用"每个可打敌人一发"，与内核同形：<c>IsLegal</c> 里的目标形状、距离、可选中、
/// DoT 最少跳数全部照常生效。自身动作只有 <c>PlanTarget.Self</c> 一个目标。
/// </para>
/// </summary>
public static class GreedyCandidates
{
    /// <summary>候选缓冲区的编译期容量：每个目录动作 × 每个敌人。</summary>
    public const int Capacity = BardActions.SlotCapacity * PlanCapacity.Enemies;

    /// <summary>
    /// 豁免进来的伶牙俐齿还要求两条 DoT 都落在这条线以内：此时合并重铺最多白丢 6×2 秒，
    /// 而它省下的那一格 GCD 是确定的。阈值是被 clip 读数逼出来的（见 `Collect` 里的注释）。
    /// </summary>
    private const long SnapshotMergeWindowMs = 6_000;

    /// <summary>
    /// 收集当前帧某一车道的候选，返回写入条数；<paramref name="truncated"/> 表示域比缓冲区大。
    /// </summary>
    /// <param name="forcedRefresh">
    /// 安全层判定"这一格必须补 DoT"时指定的续期动作（<see cref="BardSafetyPolicy.TryGetForcedRefresh"/>）。
    /// 非 <c>null</c> 时该动作无视 L2 的 <see cref="BardDirectiveVerdict.Skip"/> 直接进候选域：位是学习出来的，
    /// 学成常灭就等于把安全门饿死——用户 m00247 Q3=(a) 要求安全门优先于位。
    /// 动作本身由安全层挑（两条都快断给伶牙俐齿，只有一条快断给它自己的续期动作）。
    /// </param>
    /// <param name="opener">
    /// 起手的**期望落点**（用户 2026-11-10）：目标拍之前压住三件自带增伤，目标拍及以后放行。
    /// 默认 = 没有期望，行为与没有这条判据逐位相同。
    /// </param>
    public static int Collect(
        BardPlanningKernel kernel,
        in PlannerState state,
        in BardDirective directive,
        PlanActionKind lane,
        Span<GreedyCandidate> destination,
        out bool truncated,
        BardAction? forcedRefresh = null,
        in BardOpenerGate opener = default)
    {
        var written = 0;
        var total = 0;
        var enemyCount = Math.Min(state.EnemyCount, PlanCapacity.Enemies);
        for (var index = 0; index < BardActions.Count; index++)
        {
            var catalog = (BardAction)index;
            ref readonly var definition = ref BardActions.Of(catalog);
            if (!LaneMatches(in definition, lane))
                continue;
            if (definition.CanonicalId == 0 || definition.CanonicalId > int.MaxValue)
                continue;

            var actionId = (int)definition.CanonicalId;
            var spec = BardActionTable.Find(actionId);
            if (spec is null || BardActionTable.IsSuperseded(actionId))
                continue;

            var verdict = DirectiveApplier.Judge(in directive, actionId);

            // **安全门优先于位**：安全层判定这一格必须补 DoT 时，指定动作必须能进域，否则
            // `BardTwoLayerResolver` 在候选里找不到它、只能退回收益选择，而位常灭时
            // 它连候选都不是（实测量：入包模型 DotRefresh 头权重全负，整场 0 次伶牙俐齿）。
            var safetyForced = forcedRefresh == catalog;

            // **歌不被位剪掉**：三个歌位是"现在就唱"的加速器，不是"允不允许唱歌"的总闸。
            //
            // 这与安全门同一个理由、但更硬：位常灭时（真机故障形状、`DirectiveNet.Zero` 的单元测试）
            // 歌会整场一发不落——切歌门只剩"别把还在跳的歌扔掉"这一条时间规则，位是它唯一的上游，
            // 于是 150 秒里只有起手计划那一首放浪神。让歌绕开 Skip 之后，切歌由 `BardSongValue.Delta`
            // 驱动，位仍然可以把它升成 Fire（抢先、免估值），只是不能再把它关掉。
            var songExempt = BardSongCycle.TryTargetSong(in spec, out _);

            // **伶牙俐齿的"快照增益"豁免**：`DotRefresh` 位常灭时它连候选都不是，于是窗内的合并重铺
            // 一次都不会发生（KPI `burst-window-actions` 的 iron-jaws 项每窗都欠 1）。但无条件豁免
            // 也不行——实测 clip 会冲到 21–35（参考 10.7），因为它是把两条 DoT 剩下的整段都作废。
            // 所以只在 `BardDotRefreshGate` 判定"新快照倍率显著高于旧倍率"（> 1.216×）的那一格放行，
            // 判据与它自己的文档同源，不另写一份。
            var dotExempt = catalog == BardAction.IronJaws;

            // **起手期望**：目标拍之前压住猛者 / 战斗之声 / 光明神（用户 2026-11-10：起手是配置项，
            // 训练只产出"第 N 拍开完团辅"这个期望，打什么由 L1/L2 定）。这三件威力为零、L1 定不出价，
            // 位又没有"第几拍"的概念，所以只能用门表达；过期即解除，退回稳态。
            var skippedByBit = (verdict is BardDirectiveVerdict.Skip && !safetyForced && !songExempt)
                               || opener.Holds(actionId);

            // **单条 DoT 不许提前重铺**（2026-11-09 第 15 轮）：位亮着时 L1 也会为了快照在还剩十几秒时
            // 单独补一条，代价有两条——这条的整段存量作废（`dot-clip-per-min`），两条的相位被拉开
            // 超过一个 GCD，之后安全层只能单补、伶牙俐齿再也凑不齐（`burst-window-actions` 每窗欠一发）。
            // 参考诗人是"每 45 秒一发伶牙俐齿、单补只在首次施加"（`dot-casts` 期望 9.7 / 1.15 / 1.15）。
            // 所以单补只在**这一条真的到期**时留在域里（判据在敌人循环里按目标读剩余）；
            // 想让整对重置只能用伶牙俐齿——两条一起刷新，相位天然对齐。
            var singleDotRefresh = catalog is BardAction.CausticBite or BardAction.Stormbite;

            if (skippedByBit && !dotExempt)
                continue;
            var isFire = verdict is BardDirectiveVerdict.Fire;

            // **外部时间轴的窗禁**（协议硬掩码，不是决策）：轴里声明了爆发时段、而此刻不在允许段内时，
            // 四个开关一律不进候选域。
            //
            // 内核的候选域里也有一条同源的门（`BardPlanningKernel` 的窗外门），但 L1 不复用那个域，
            // 所以必须在这里再判一次——否则"轴里禁止爆发"会被 L2 的位直接压过去，写轴的人以为
            // 自己关掉了爆发、实际一发不落。判据只读 `PlannerState` 的两个字段，与内核同源：
            // `BurstWindowKnown == false`（没报）时不参与，与那一道门逐位一致。
            if (state.BurstWindowKnown && !state.InBurstWindow && BardBurstSwitches.IsSwitch(spec))
                continue;

            // **打不完就推迟**（用户 2026-11-09 口径，FFLogs 20 份 m2s parse 佐证）：时间轴只声明了
            // "接下来整段打不到"、没声明允许段时，离不可选中不足一个爆发窗就先不开团辅——开了也是
            // 一半落在空档里。有允许段时不进这条：那一段已经是写轴的人替我们判过的权威窗。
            if (BardBurstDeferral.ShouldDefer(in state) && BardBurstSwitches.IsSwitch(spec))
                continue;

            // **换歌门的时间部分**（同样不是决策）：歌还在唱时，还没到该切的时刻就不进候选域。
            //
            // 这一条必须保留，理由是算术上的：歌 45 秒、复唱 120 秒，提前切掉等于把剩下那 20 多秒
            // 白烧——三首歌在 35 秒内被烧完后会有 80 秒完全无歌。L1 估不出这个代价（`SongValue`
            // 只比"旧歌剩余几跳 vs 新歌满 14 跳"），详见 `BardSongCutGate` 的类型注释。
            //
            // 切哪一首已经不由门回答：§7 Step 3 删掉了"必须切周期下一首"与"到点即唱升 Fire"，
            // 三首歌各靠自己的 Fire 位与 `BardSongValue.Delta` 竞争；位全灭时由后者独撑。
            if (!BardSongCutGate.ShouldOffer(in state, spec))
                continue;

            // **增伤窗前的短蓄**（≤15 秒）：L1 的单步估值看不见"十秒后同一发会多出三重增伤"，
            // 于是载荷总落在窗外（`burst-window-actions` 14/23/22 vs 参考 1.6/2.15/5.05）。
            // 判据与代价上限见 `BardWindowHold`：只压载荷、只压窗前的最后一小段。
            if (BardWindowHold.ShouldHold(in state, spec))
                continue;

            // **完美音调的层数门**（改造方案 §5.4「`pp-stacks-at-cast` 分布」的落点）：
            // 诗心没攒满、而这首歌在切走之前还落得下下一拍时，这一发不进候选域。
            //
            // 这道门在 2026-11-08（用户 m00065「非安全的门交给 AI 学」）随其余资源门一起从生产域撤掉，
            // 只在 `BardPlanningKernel` 的搜索剪枝里留着——于是生产 L1 完全不受它约束。实测（2026-11-10，
            // 三场 `eval --suite=reference`）撤掉期间每场 47–53 发完美音调里 26/37/45 发落在 1 层
            // （`resource-waste` 的 `pitchPerfectLowRepertoire`），而把这一门接回 L1 之后：
            // 低层发数 26/37/45 → 0/0/0、总发数 49/47/53 → 14/20/20、`buff-covered-ogcds` 35/39/31 → 18/22/19，
            // 真实威力 77010/107275/103395 → 77150/108115/104055（三场全正，aggregate 23309.73 → 23432.86）。
            // 也就是说"低层诗心"不是 L2 能学出来的东西——位是二值的，没有"这一发先不打"这个位。
            if (!BardPitchPerfectGate.ShouldOffer(in state, spec))
                continue;

            var isAoe = (definition.Tags & BardActionTag.Aoe) != 0;

            if (BardActionTable.RequiresHostileTarget(spec))
            {
                for (var enemy = 0; enemy < enemyCount; enemy++)
                {
                    if (!state.Enemies[enemy].IsUsed)
                        continue;

                    // 豁免进来的伶牙俐齿还要过两道判据：这一发确实在升级快照（`BardDotRefreshGate`），
                    // 且两条 DoT 都已进入"快要重铺"的那一段（≤ 6 秒）。后者是 clip 的闸门：
                    // 只要其中一条还很新，合并重铺就是把它的整段存量作废（实测只放前者时
                    // `dot-clip-per-min[caustic]` 9.3 → 13.0，参考 10.7）。
                    if (skippedByBit
                        && !(BardDotRefreshGate.ShouldOffer(in state, spec, state.Enemies[enemy].Identity)
                             && BardDotRefreshGate.AllDotsWithin(
                                 in state, spec, state.Enemies[enemy].Identity, SnapshotMergeWindowMs)))
                        continue;

                    if (singleDotRefresh && !safetyForced
                        && BardDotRefreshGate.DotRemaining(
                               in state, spec, state.Enemies[enemy].Identity) > BardDotRefreshGate.RefreshDeadlineMs)
                        continue;

                    total += Emit(
                        kernel, in state, catalog, actionId, lane, isFire,
                        PlanTarget.EnemyOf(state.Enemies[enemy].Identity), isAoe ? CoverageFactor(in state, enemy) : 1,
                        destination, ref written);
                }
            }
            else
            {
                // 不带敌对目标形状的动作走自身目标，但**群体技能仍然要按覆盖数放大**：
                // 目录里 `Ladonsbite` / `Shadowbite` 声明的是 Self（事实表里它们也没有 target 侧
                // 状态，内核因此只接受 `PlanTarget.Self`），而它们的伤害实际落在"当前目标周围"。
                // 覆盖数取槽 0（= 当前目标）那一格——那正是这发会落在的位置。
                total += Emit(
                    kernel, in state, catalog, actionId, lane, isFire, PlanTarget.Self,
                    isAoe ? CurrentTargetCoverage(in state) : 1,
                    destination, ref written);
            }
        }

        truncated = total > destination.Length;
        return written;
    }

    // 写一条候选；返回这条是否算进域（合法且读数有限）。缓冲区满时只计数不写，由 truncated 报告。
    private static int Emit(
        BardPlanningKernel kernel,
        in PlannerState state,
        BardAction catalog,
        int actionId,
        PlanActionKind lane,
        bool isFire,
        PlanTarget target,
        int coverage,
        Span<GreedyCandidate> destination,
        ref int written)
    {
        var action = PlanAction.Of(actionId, lane, target);
        if (!kernel.IsLegal(state, action, out _))
            return 0;

        var gain = isFire ? 0f : BardExpectedGain.Of(kernel, state, action);
        if (!float.IsFinite(gain))
            return 0;

        // **群体技能按覆盖数放大**：`PlanEnemySlot.AoeCoverage` 是投影层用一次圆判定数出来的
        // "以这个敌人为圆心能打到几个"（0 = 没算过，按单体处理）。内核的 `BardDamageModel`
        // 里也用 `Math.Max(1, HostileCount)` 放大同一批动作，这里沿用同一口径——
        // 训练器是单目标场景（覆盖恒 1），所以读数口径不变。
        if (coverage > 1)
            gain *= coverage;

        if (written < destination.Length)
            destination[written++] = new GreedyCandidate(catalog, in action, gain, isFire, coverage);
        return 1;
    }

    // 群体技能以这个敌人为中心能打到几个。0（没算过）按 1 处理，见 `PlanEnemySlot.AoeCoverage`。
    private static int CoverageFactor(in PlannerState state, int enemy)
    {
        var coverage = state.Enemies[enemy].AoeCoverage;
        return coverage <= 1 ? 1 : coverage;
    }

    // 自身目标的群体技能落在"当前目标周围"，所以覆盖数取槽 0。槽 0 不是当前目标（投影层
    // 保证当前目标先占槽 0，这里的兜底只是防投影退化）时按单体处理。
    private static int CurrentTargetCoverage(in PlannerState state) =>
        state.EnemyCount > 0 ? CoverageFactor(in state, 0) : 1;

    // 车道只按目录标签分：标签是静态事实，和词表/权重同源。
    private static bool LaneMatches(in BardActionDef definition, PlanActionKind lane) => lane switch
    {
        PlanActionKind.Gcd => (definition.Tags & BardActionTag.Gcd) != 0,
        PlanActionKind.Ogcd => (definition.Tags & BardActionTag.Ogcd) != 0,
        _ => false,
    };
}

