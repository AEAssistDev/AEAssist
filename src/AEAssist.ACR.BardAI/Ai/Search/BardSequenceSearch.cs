using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 一次束搜索的决策：最优序列的**第一发 GCD**、它在第一槽里选的两发 oGCD，以及那条序列的分数。
/// 两条 lane 读的是**同一次搜索的同一个结果**（<see cref="BardDecisionLoop"/> 按帧缓存，A1-4），所以"GCD 与 oGCD 来自同一条
/// 序列"不是口头约定。
/// </summary>
/// <param name="Gcd">第一槽的 GCD；<c>null</c> = 搜索没找到任何合法 GCD（那一帧不该出手）。</param>
/// <param name="FirstOgcd">第一槽的第一发 oGCD；<c>null</c> = 那一槽没插 oGCD。</param>
/// <param name="SecondOgcd">第一槽的第二发 oGCD。</param>
/// <param name="Score">最优序列的分数 = 累计伤害 + 终止存量（伤害单位）。</param>
/// <param name="Slots">这条序列实际决定了几个 GCD 槽。</param>
/// <param name="SongPlanPick">
/// 第一槽的第一发 oGCD 是否来自 B 的歌轴那一档（放浪神重唱）。它只由 <c>--song-plan=auto</c> 产生；
/// 单格 `SwitchValue` 会把"顶掉当前歌"算成负分，所以调用方要知道"这一发是结构动作"而不是普通打分结果。
/// </param>
/// <param name="Target">这条序列面向的目标；null = 当前目标。只有两个 focus 的第二次搜索会填它。</param>
public readonly record struct BardSequenceDecision(
    BardAction? Gcd,
    BardAction? FirstOgcd,
    BardAction? SecondOgcd,
    double Score,
    int Slots,
    bool SongPlanPick = false,
    BardTarget? Target = null);

/// <summary>
/// 短视界束搜索：把候选动作放进未来几个 GCD 槽里各跑一遍（<see cref="BardRollout"/>），
/// 按"累计伤害 + 终止存量"选第一发。
/// **单格定价留不住东西**，所以这里比整条序列的累计伤害："现在打 A / 现在打 B / A 留到两格后"
/// 是跨格比较，只有把几条路都走一遍才分得出来（P2 实测单格分只留住伶牙俐齿 18 次）。
/// 四个写死的口径：
/// <list type="number">
/// <item>**决策单元是一个 GCD 槽（2 500 ms）**，槽内最多两发 oGCD。GCD 先、oGCD 后——同一槽的
/// oGCD buff **不会**回头加成这一发 GCD。</item>
/// <item>**分支**：GCD 候选取可用且未被玩家禁用里 `ObjectiveDamage` 前 <see cref="GcdBranches"/> 个，
/// 再**并上**三个结构动作（伶牙俐齿 / 烈毒咬箭 / 狂风蚀箭——它们分低也必须进，否则"补 DoT"
/// 永远不在搜索空间里）。oGCD 也分支：每个 GCD 槽生成 0–2 发的集合
/// （<see cref="CollectOgcdOptions"/>），由节点分裁决，上限见 <see cref="MaxOgcdOptions"/>。</item>
/// <item>**结构动作**（歌的三档 / 到期的爆发开关）沿用旧资格、永远先做，顺序按旧档位；**纯伤害**
/// 按"打进 rollout 之后的 `LeafScore` 边际"排序取前二——不是按即时伤害。**歌必须排最前**：不唱歌
/// 攒不到诗心，没有诗心就没有灵魂之声，绝峰箭 / 爆破箭整条通道整场消失——而歌本身的伤害只值
/// 几十点，纯按伤害排它永远进不了前二。歌轴（`songOnBurst` 的放浪神重唱档）的理由见
/// `BardPolicy.DefaultSongPlan`。</item>
/// <item>**终止存量**：搜索结束时两条 DoT 的剩余跳数按各自快照倍率折成伤害计入。不补这一项，
/// "挂上 DoT 就结束"会被误判成亏（45 秒的 DoT 周期装不进 10–20 秒视界）。</item>
/// </list>
/// **分数 = 累计伤害 + 终止存量**：累计伤害只含 <see cref="BardRollout.Damage"/>（DoT 跳伤）加调用方
/// 按 <see cref="ImmediateDamage"/> 记的动作伤害；团辅另按 θ 记队伍那份增量
/// （<see cref="PartyCredit"/>）。
/// </summary>
public sealed class BardSequenceSearch
{
    /// <summary>默认深度：8 个 GCD 槽（20 秒）。</summary>
    public const int DefaultDepth = 8;

    public const int DefaultBeamWidth = 8;

    /// <summary>
    /// GCD 分支上限（按 `ObjectiveDamage` 取前几）的**出厂默认**。实际取值来自
    /// <see cref="BardSearchSettings.GcdBranches"/>（训练器 `--gcd-branches=`，D6 的坐标搜索）；
    /// 默认路径两位数字相同，所以读数逐位不变。
    /// </summary>
    public const int GcdBranches = 6;

    /// <summary>
    /// 每个 GCD 槽最多几发 oGCD 的**出厂默认**。实际取值来自
    /// <see cref="BardSearchSettings.OgcdPerSlot"/>（训练器 `--ogcd-per-slot=`）；执行层与
    /// <see cref="OgcdOption"/> 都只有两发的位置，所以 > 2 的取值在搜索里仍是"两个位置"。
    /// </summary>
    public const int OgcdPerSlot = 2;

    /// <summary>
    /// 每个 GCD 槽最多展开几个 **oGCD 集合**（`ogcdOption` 的分支上限）：结构动作本身、结构 + 最优单发、
    /// 以及无结构时的 `∅` / 最优单发 / 最优双发。`CollectOgcdOptions` 目前最多产出 3 个；本常量是束缓冲与
    /// `_next` 容量的兜底，也是收益参数 `BardTuning.OgcdSetBranches`（先验 4）的夹取上界。
    /// </summary>
    public const int MaxOgcdOptions = 4;

    /// <summary>
    /// 集合枚举展开成**多分支**的槽数（从第一槽数起）。更深的槽只保留**同一叶分准则的单步最优集合**。
    /// 只有前几槽的取法会被执行（`BardSequenceDecision` 只读第一槽），而每个 GCD × 每个集合都进束会
    /// 让"同一个 GCD 的 2–3 个变体"挤掉别的 GCD 分支：2026-10-25 的 B1b 实测，全深度展开
    /// `Selection` **28 770**（−2.9 %），只在第一槽展开 **29 576**（−0.23 %）。所以展开面收在
    /// 决策真正落地的那一槽；更深处的集合仍按叶分选，**不是**退回档位贪心。
    /// </summary>
    public const int OgcdOptionSlots = 1;

    /// <summary>开窗门的哨兵：不做门（P3b 的行为，--window-plan=off）。</summary>
    public const long NoWindowGate = long.MinValue;

    // **结构动作**的三档（数值越小越先取）。`SongPlanBand` 只在 B 的 songOnBurst 打开、
    // 且"放浪神就绪 + 规划窗在覆盖范围内"时才可能有候选；Off 时它就是空档，档序与改造前一致。
    // 纯伤害不在这三档里——它由 `CollectDamageOgcdShortlist` 按叶分边际单独排。

    // 放浪神覆盖门的前视容差（毫秒）：规划窗起点比节点时刻早 1 秒以内仍然算"还来得及"。

    // 完美音调"最后一发"的收尾余量（毫秒）不在本类：它是收益参数的一维
    // `BardTuning.PitchPerfectSlackMs`（先验 200）——再落一层诗心已经来不及（下一跳诗心落在切歌之后）
    // 时，手上的层数就必须打掉；这一点余量只保证这一发 oGCD 还插得进去。

    /// <summary>
    /// 伶牙俐齿安全冗余的默认值（毫秒）：**用户可调**（`BardAiSettings.IronJawsSafety`，默认 2 秒）。
    /// 定义在 <see cref="BardSafetyPolicy.DefaultIronJawsSafetyMs"/>（B-安全层），这里保留同名常量作别名。
    /// </summary>
    public const long DefaultIronJawsSafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs;

    // 绝峰箭为爆发窗留多久（毫秒）不在本类：收益参数的一维
    // `BardTuning.ApexHoldForWindowMs`（先验 5 000）——窗口在这段时间内打开时，把"已经够 80 点"的
    // 绝峰箭压到窗口里；窗口更远就现在打（溢出与更晚的复唱都不划算）。

    // 复杂度上限：深度/束宽都由调用方给，这里只兜住"手滑传个 1000"；再长只是白烧算力。
    private const int MaxDepth = 32;
    private const int MaxBeamWidth = 32;

    private Node[] _beam = [];
    private Node[] _next = [];

    // 本次搜索的 DoT 估值终点（`Decide` 开头落地，节点分只读它）：`_horizonEndMs` =
    // 根帧时刻 + 一个 DoT 周期，再被战斗结束夹住（`long.MaxValue` = 不截断，公开的静态
    // `LeafScore` 用它）。叶子按自己的 `NowMs` 从它扣，所以"刷新把尾巴往后推"不再白赚。
    private long _horizonEndMs = long.MaxValue;

    // 本次搜索的收益参数集（`Decide` 开头落地）。私有 helper 读它；公开静态判据按参数收，见各自的签名。
    // 先验只是"还没搜索过"的初值，不会参与任何决策。
    private BardTuning _tuning = BardTuning.Prior;

    /// <summary>
    /// D3 的影子价格（`brd-prices-v1`）。**null = 没有这一层**（默认）：叶子仍是
    /// `Damage + TerminalStock`，与引入价格层之前逐位相同。非 null 时节点分追加
    /// `Σ price·x − gcdOpportunity × 已用 GCD 槽`（`x` 的口径见 <see cref="BardPrices"/>）。
    /// 由 `BardPolicyOptions.Prices` 经 `BardDecisionLoop` 一次性装配；搜索本身不改它。
    /// </summary>
    public BardPrices? Prices { get; set; }

    /// <summary>
    /// D4 的续期价值（`brd-utility-v1`，opt-in）。**null = 没有这一层**（默认）：叶子仍是
    /// `Damage + TerminalStock`（再叠 D3 的价格项），与引入价值层之前逐位相同。非 null 时叶分换成
    /// `Damage + V(s)`：`V` 是"从这个状态起到战斗结束的期望伤害"，已含 DoT 剩余，所以**不再加**
    /// `TerminalStock`（两项并加会重复计数）。`model = advantage` 时 `V(s)` 是 `max_a Q(s, a)`，
    /// 并且第一槽的 GCD 由决策帧上的 `argmax_a Q(s,a)` 钉死（见 `_forcedFirstAction`）——状态主项
    /// 在帧内被消掉，不会用 afterstate 的 DoT 剩余去惩罚刷新。值由 `BardPolicyOptions.Utility` 经
    /// `BardDecisionLoop` 一次性装配；搜索本身不改它。
    /// </summary>
    public BardUtility? Utility { get; set; }

    /// <summary>本次搜索的决策帧（`Decide` 开头落地；价值层的特征要读它）。</summary>
    private BardState _frame;

    /// <summary>本次搜索的**绝对战斗结束时刻**（`Decide` 开头落地；≤ 0 = 不知道）。</summary>
    private long _utilityFightEndElapsedMs;

    /// <summary>
    /// 本次搜索第一槽要钉死的 GCD（只有 `model = advantage` 的价值层会设置；null = 不钉）。
    /// 由 `Decide` 在决策帧上对生产候选面取 `argmax_a Q(s,a)` 得到，`CollectGcdCandidates` 在
    /// `firstSlot` 时只保留它；候选面里没有它时退回不钉（节点自己的 oGCD 可能改了可用性）。
    /// </summary>
    private BardAction? _forcedFirstAction;

    /// <summary>最近一次搜索的最优 GCD 序列（只读诊断；长度 = 深度，未决定的位置是 default）。</summary>
    public BardAction[] LastSequence { get; private set; } = [];

    /// <summary>最近一次搜索展开了多少个子节点（只读诊断，算力读数用）。</summary>
    public int LastExpansions { get; private set; }

    /// <summary>最近一次搜索实际用的每槽 oGCD 预算（只读诊断；默认 = <see cref="OgcdPerSlot"/>）。</summary>
    public int LastOgcdPerSlot { get; private set; } = OgcdPerSlot;

    /// <summary>最近一次搜索实际用的 GCD 分支上限（只读诊断；默认 = <see cref="GcdBranches"/>）。</summary>
    public int LastGcdBranches { get; private set; } = GcdBranches;

    /// <summary>最近一次搜索落地的 DoT 估值终点（只读诊断；`long.MaxValue` = 不截断）。</summary>
    public long LastHorizonEndMs => _horizonEndMs;

    /// <summary>
    /// 搜一次，返回第一槽该打什么。入参收成一个 <see cref="BardSearchRequest"/>（A5）：每次搜索
    /// 变化的是根 rollout / 决策帧 / 第一槽位图 / 根帧剩余秒，其余设置一帧只装配一次。
    /// </summary>
    /// <param name="request">这一次搜索的请求（见 <see cref="BardSearchRequest"/>）。</param>
    public BardSequenceDecision Decide(in BardSearchRequest request)
    {
        // 拆成局部量与拆分前逐个参数等价：`ref readonly` 取根 rollout / 帧 / 参数集，避免整份拷贝。
        ref readonly var root = ref request.Root;
        ref readonly var frame = ref request.Frame;
        var control = request.Control;
        ref readonly var tuning = ref request.Tuning;
        var firstSlotAllowed = request.FirstSlotAllowed;
        var settings = request.Settings;
        var depth = settings.Depth;
        var beamWidth = settings.BeamWidth;
        // D6：两个结构整数也从设置进（默认 = 出厂常量，所以不给新开关时逐位不变）。
        // oGCD 容量夹到 1..MaxOgcdOptions：0 会让根槽没有入口，> MaxOgcdOptions 只是白占缓冲。
        var ogcdPerSlot = Math.Clamp(settings.OgcdPerSlot, 1, MaxOgcdOptions);
        // GCD 分支数夹到候选动作总数：超过它只是空转，小于 1 会让整棵搜索树空掉。
        var gcdBranches = Math.Clamp(settings.GcdBranches, 1, BardActions.Count);
        LastOgcdPerSlot = ogcdPerSlot;
        LastGcdBranches = gcdBranches;
        var windowStartRelativeMs = settings.WindowStartRelativeMs;
        var songOnBurst = settings.SongOnBurst;
        var songWindowStartRelativeMs = settings.SongWindowStartRelativeMs;
        var fightRemainingSec = request.FightRemainingSec;
        var ironJawsSafetyMs = settings.IronJawsSafetyMs;
        // 这一帧的收益参数：私有 helper（`Expand` / `CollectDamageOgcdShortlist`）与静态判据都读它。
        _tuning = tuning;
        // D4：价值层要的特征读决策帧；战斗结束时刻只在这里算一次（子节点靠 `roll.NowMs` 扣）。
        // `FightRemainingSec` 未知（null）时留 0 = "不知道"，特征层按 `NominalHorizonMs` 假装一个终点。
        _frame = frame;
        _utilityFightEndElapsedMs = fightRemainingSec is { } remainingSec
                                    && double.IsFinite(remainingSec) && remainingSec > 0d
            ? frame.ElapsedMs + (long)Math.Round(remainingSec * 1_000d)
            : 0L;
        depth = Math.Clamp(depth, 1, MaxDepth);
        beamWidth = Math.Clamp(beamWidth, 1, MaxBeamWidth);
        EnsureBuffers(depth, beamWidth, gcdBranches);
        LastExpansions = 0;
        // DoT 估值终点 = 根帧时刻 + 一个 DoT 周期，再被战斗结束夹住；它与叶子自己的时刻无关。
        // 非有限值（NaN / ±∞）按"不知道"处理：否则 unchecked 的 long 转换会得到 0 或 long.MinValue。
        _horizonEndMs = root.NowMs + BardRollout.DotDurationMs;
        if (fightRemainingSec is { } fightSec && double.IsFinite(fightSec) && fightSec > 0d)
        {
            var cappedMs = (long)(Math.Min(BardRollout.DotDurationMs / 1_000d, fightSec) * 1_000d);
            if (cappedMs < BardRollout.DotDurationMs)
                _horizonEndMs = root.NowMs + cappedMs;
        }

        // **槽 0 很可能落在 GCD 中间**（真机绝大多数帧就是这样：GCD 还剩 0..2 500 ms）。那段时间里
        // 还能插两发 oGCD，而"插什么"与 GCD 分支无关（oGCD 集合在 GCD 之前就定完）——所以先一次性做掉，
        // 再把时间推到 GCD 边界，让所有分支从同一个边界起跑。**不做这一步的话**：只要搜索不是恰好在
        // GCD 就绪那一帧跑，第一槽就没有 GCD 候选、`FirstOgcd` 恒 null，oGCD lane 会整场不出手
        // （歌/战斗之声/光明神全丢，实测 partyBuff 0）。
        var start = root.Clone();
        // 两个溢出价是收益参数：根 rollout 按当次参数集覆盖，子分支靠 `Clone` 继承（`Start` 落的是先验）。
        start.SoulVoiceOverflowPrice = tuning.SoulVoiceOverflowPrice;
        start.RepertoireOverflowPrice = tuning.RepertoireOverflowPrice;
        var gapToGcd = start.GcdRemainingMs();
        // D4 第二轮：优势模型的诱导策略是**决策帧上的 `argmax_a Q(s,a)`**。搜索仍负责 oGCD 与歌轴，
        // 但第一槽的 GCD 钉在 Q 的 argmax 上：状态主项（含 DoT 剩余）在同一个决策帧上被消掉，不会像
        // 第一轮那样用 afterstate 的 V 惩罚"刷新后 DoT 剩余变高"。候选面 = 生产的第一槽候选面
        // （Ready / 控制 / DoT 黑名单 / 绝峰箭与伶牙俐齿的到期门都照旧）。
        _forcedFirstAction = null;
        if (Utility is { Model: BardUtilityModel.Advantage } advantage)
        {
            var decisionFrame = start.Clone();
            if (gapToGcd > 0)
                decisionFrame.Advance(gapToGcd);
            Span<BardAction> decisionCandidates = stackalloc BardAction[BardActions.Count];
            var decisionCount = CollectGcdCandidates(
                in decisionFrame, in frame, control, in tuning, windowStartRelativeMs, ironJawsSafetyMs,
                firstSlotAllowed, firstSlot: true, useFrameReadiness: gapToGcd == 0, BardActions.Count,
                decisionCandidates);
            var bestValue = double.NegativeInfinity;
            for (var candidate = 0; candidate < decisionCount; candidate++)
            {
                var value = advantage.ActionValue(
                    in decisionFrame, in frame, _utilityFightEndElapsedMs, decisionCandidates[candidate]);
                if (value > bestValue)
                {
                    bestValue = value;
                    _forcedFirstAction = decisionCandidates[candidate];
                }
            }
        }

        var beamCount = 0;
        // 这一帧的 oGCD 在 GCD 之前就要插：**每个选项一个根节点**（B1b 的集合枚举）。
        // 每个根节点都要自己一份状态——`Advance(gapToGcd)` 会改复唱与 DoT 跳。
        if (gapToGcd > 0)
        {
            Span<OgcdOption> rootOptions = stackalloc OgcdOption[MaxOgcdOptions];
            Span<BardAction> preApplied = stackalloc BardAction[ogcdPerSlot];
            var optionCount = CollectOgcdOptions(
                in start, in frame, control, in tuning, windowStartRelativeMs, songOnBurst,
                songWindowStartRelativeMs, ogcdPerSlot, rootOptions);
            // 没有可打的动作时也要有"这一槽不插 oGCD"的根，否则整棵搜索树没有入口。
            if (optionCount == 0)
                rootOptions[optionCount++] = OgcdOption.Empty;

            for (var optionIndex = 0; optionIndex < optionCount; optionIndex++)
            {
                var rootOption = rootOptions[optionIndex];
                var rootNode = new Node
                {
                    Rollout = start.Clone(),
                    Sequence = new BardAction[depth],
                    Decided = 0,
                    SongPlanPick = rootOption.SongPlanFirst,
                };
                var appliedCount = BardOgcdOptions.ApplyOption(ref rootNode.Rollout, in frame, in tuning, in rootOption, preApplied);
                for (var index = 0; index < appliedCount; index++)
                {
                    if (rootNode.FirstOgcd is null)
                        rootNode.FirstOgcd = preApplied[index];
                    else if (rootNode.SecondOgcd is null)
                        rootNode.SecondOgcd = preApplied[index];
                }

                rootNode.Rollout.Advance(gapToGcd);
                rootNode.Score = LeafScore(in rootNode.Rollout, 0);
                _beam[beamCount++] = rootNode;
            }

            // 根节点之间也要按同一个尺子排：`beamWidth` 小于选项数时第一槽的展开面才不会被
            // "结构动作优先"这种生成顺序决定。
            Array.Sort(_beam, 0, beamCount, NodeComparer.Instance);
        }
        else
        {
            _beam[0] = new Node
            {
                Rollout = start,
                Sequence = new BardAction[depth],
                Decided = 0,
                Score = LeafScore(in start, 0),
            };
            beamCount = 1;
        }

        // 每个槽的候选缓冲只开一次（`Expand` 是顺序消费的，不需要每节点一份）。
        Span<BardAction> gcdCandidates = stackalloc BardAction[BardActions.Count];
        Span<OgcdOption> ogcdOptions = stackalloc OgcdOption[MaxOgcdOptions];
        Span<BardAction> appliedPicks = stackalloc BardAction[ogcdPerSlot];
        // 第一槽的两发 oGCD 已经在上面花掉了，就没有余量给"GCD 之后的插槽"。
        var firstSlotOgcdBudget = gapToGcd > 0 ? 0 : ogcdPerSlot;

        for (var slot = 0; slot < depth && beamCount > 0; slot++)
        {
            var nextCount = 0;
            for (var nodeIndex = 0; nodeIndex < beamCount; nodeIndex++)
            {
                ref readonly var node = ref _beam[nodeIndex];
                var candidateCount = CollectGcdCandidates(
                    in node.Rollout, in frame, control, in tuning, windowStartRelativeMs, ironJawsSafetyMs,
                    firstSlotAllowed, slot == 0, slot == 0 && gapToGcd == 0, gcdBranches,
                    gcdCandidates, _forcedFirstAction);
                var ogcdBudget = slot == 0 ? firstSlotOgcdBudget : ogcdPerSlot;
                for (var candidate = 0; candidate < candidateCount; candidate++)
                {
                    nextCount += Expand(
                        in node, in frame, control, gcdCandidates[candidate], slot, ogcdBudget,
                        windowStartRelativeMs, songOnBurst, songWindowStartRelativeMs,
                        ogcdOptions, appliedPicks, _next.AsSpan(nextCount));
                }
            }

            if (nextCount == 0)
                break;

            Array.Sort(_next, 0, nextCount, NodeComparer.Instance);
            beamCount = nextCount < beamWidth ? nextCount : beamWidth;
            for (var index = 0; index < beamCount; index++)
                _beam[index] = _next[index];
        }

        if (beamCount == 0)
        {
            LastSequence = [];
            return new BardSequenceDecision(null, null, null, 0, 0);
        }

        var best = _beam[0];

        // **`Sequence[0]` 在"一个候选都没收集到"时仍是 `default(BardAction)`，
        // 而 `BardAction` 的 0 号是 `BurstShot`。** 于是这条兜底会把"没有候选"报成"打爆发射击"，
        // 而且 `LastGcdCandidate` 也显示成 BurstShot——看起来像一次正常决策。
        //
        // 候选面为空有两个来源：根本不可用，或者**被禁用**。后者今天一定为空（玩家关掉全部 GCD /
        // 约束禁掉全部 GCD），于是"禁掉全部 GCD"这条约束的效果在真实提交面上被这条兜底原样吃掉：
        // 候选为空、`IsBlocked` 为真，而 `ResolveGcd` 照样返回 `Execute/BurstShot`。
        //
        // 判据：`Decided` 是"这一槽真的展开过动作"的计数器。它是 0 就说明一个动作都没选出来，
        // 此时必须报"没有决策"，不能拿 `Sequence[0]` 的零值冒充。
        if (best.Decided == 0)
        {
            LastSequence = [];
            return new BardSequenceDecision(null, null, null, 0, 0);
        }

        LastSequence = best.Sequence;
        return new BardSequenceDecision(
            best.Sequence[0], best.FirstOgcd, best.SecondOgcd, best.Score, best.Decided, best.SongPlanPick);
    }

    // ── 展开一个分支 ────────────────────────────────────────────────────────────────

    // 展开一个 GCD 槽：**一个 GCD 可能展开成 1..MaxOgcdOptions 个子节点**（每个 oGCD 集合一个）。
    private int Expand(
        in Node parent,
        in BardState frame,
        BardControl control,
        BardAction gcdAction,
        int slot,
        int ogcdBudget,
        long windowStartRelativeMs,
        bool songOnBurst,
        long songWindowStartRelativeMs,
        Span<OgcdOption> options,
        Span<BardAction> applied,
        Span<Node> destination)
    {
        var child = parent;
        // 三张逐动作表是内联值：子分支必须有自己的一份，`Clone` 就是整份结构体的值拷贝（不分配）。
        child.Rollout = parent.Rollout.Clone();

        // ① GCD：先按"打之前"的状态定价（倍率、proc、歌都在这一份上），再提交、再推进。
        var state = child.Rollout.ToState(in frame);
        child.Rollout.Damage += ImmediateDamage(in state, gcdAction) + PartyCredit(in state, gcdAction, in _tuning);
        child.Rollout.SubmitGcd(gcdAction, BardDamageModel.CurrentMultiplier(in state));

        // ② 槽内 oGCD：生成集合（结构动作 + 按叶分边际排的纯伤害短名单），每个集合一个子节点。
        // 集合里的每一发在 apply 前都重新问一次 `CanUse`——前一发可能改了倍率 / proc / 诗心；
        // 不可用就跳过那一发，**不回退成贪心**（回退会把"搜索选的集合"又变成"贪心选的集合"）。
        var optionCount = 0;
        if (ogcdBudget > 0)
        {
            optionCount = CollectOgcdOptions(
                in child.Rollout, in frame, control, in _tuning, windowStartRelativeMs, songOnBurst,
                songWindowStartRelativeMs, ogcdBudget, options);
        }

        if (optionCount == 0)
            options[optionCount++] = OgcdOption.Empty;
        // 集合枚举只在前 `OgcdOptionSlots` 个槽展开成多分支；更深的槽用**同一叶分准则**的单步最优集合
        // （仍然是比较"哪个集合把 rollout 推得更好"，不是按档位贪心）。理由见 `OgcdOptionSlots`。
        if (slot >= OgcdOptionSlots && optionCount > 1)
            optionCount = BardOgcdOptions.KeepBest(in child.Rollout, in frame, in _tuning, LeafContext, options, optionCount);

        // 集合 1..n 的基准（GCD 打完、oGCD 还没打）必须在集合 0 改状态**之前**克隆出来。
        // 只有一个集合时（绝大多数展开）不拷：`baseRollout` 只被 `optionIndex > 0` 的路径读，
        // 而 `BardRollout` 现在是 392 字节的值类型，写 `default` 也等于白清一遍。
        var baseRollout = default(BardRollout);
        if (optionCount > 1)
            baseRollout = child.Rollout;

        var written = 0;
        for (var optionIndex = 0; optionIndex < optionCount; optionIndex++)
        {
            var node = child;
            if (optionIndex > 0)
                node.Rollout = baseRollout.Clone();
            var appliedCount = BardOgcdOptions.ApplyOption(ref node.Rollout, in frame, in _tuning, in options[optionIndex], applied);
            if (slot == 0 && ogcdBudget > 0)
            {
                node.SongPlanPick = options[optionIndex].SongPlanFirst;
                for (var index = 0; index < appliedCount; index++)
                {
                    if (node.FirstOgcd is null)
                        node.FirstOgcd = applied[index];
                    else if (node.SecondOgcd is null)
                        node.SecondOgcd = applied[index];
                }
            }

            // ③ 推进一格（DoT 跳、复唱、buff、proc、量谱节拍都在 `Advance` 里）。这一步之前先量一下
            // "这一槽立刻兑现了多少"，平手时用它裁决（见 `NodeComparer`）。
            var slotImmediate = (float)(node.Rollout.Damage - parent.Rollout.Damage);
            node.Rollout.Advance(BardRollout.GcdSlotMs);

            // 序列：每个子分支都要自己的一份（父节点的数组在兄弟分支之间共享）。
            var sequence = new BardAction[parent.Sequence.Length];
            Array.Copy(parent.Sequence, sequence, slot);
            sequence[slot] = gcdAction;
            node.Sequence = sequence;
            node.Decided = slot + 1;
            node.Score = LeafScore(in node.Rollout, node.Decided);
            node.FrontLoad = slot == 0 ? slotImmediate : parent.FrontLoad;
            LastExpansions++;
            destination[written++] = node;
        }

        return written;
    }

    // ── 候选 ────────────────────────────────────────────────────────────────────────

    private static int CollectGcdCandidates(
        in BardRollout roll,
        in BardState frame,
        BardControl control,
        in BardTuning tuning,
        long windowStartRelativeMs,
        long ironJawsSafetyMs,
        ReadOnlySpan<bool> firstSlotAllowed,
        bool firstSlot,
        bool useFrameReadiness,
        int gcdBranches,
        Span<BardAction> destination,
        BardAction? forcedFirstAction = null)
    {
        Span<BardAction> usable = stackalloc BardAction[BardActions.Count];
        Span<float> scores = stackalloc float[BardActions.Count];
        Span<bool> taken = stackalloc bool[BardActions.Count];
        var state = roll.ToState(in frame);
        var count = 0;
        // DoT 黑名单是硬约束：三条 DoT 连候选都不进，避免“估值低但还是被结构动作并回来”。
        var dotBlocked = frame.CurrentTarget.IsDotBlacklisted;

        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Gcd) == 0)
                continue;
            if (dotBlocked && (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
                continue;
            if (control.IsBlocked(action))
                continue;
            // 绝峰箭：攒够 80 点（爆破箭门槛）之前不进候选——早打是负收益，见 `ApexArrowDue`。
            if (action == BardAction.ApexArrow && !ApexArrowDue(in roll, windowStartRelativeMs, in tuning))
                continue;
            // 伶牙俐齿：只在刷新窗口里（或倍率值得重拍时）进候选，见 `IronJawsDue`。
            if (action == BardAction.IronJaws && !IronJawsDue(in roll, in state, ironJawsSafetyMs, in tuning))
                continue;
            // 第一槽**且 GCD 就在这一拍**时用帧上的可用性（它还含射程 / 等级 / 目标这些 rollout
            // 看不到的事实）；其它情况一律用 rollout 自己的判据——帧上看不到未来，rollout 里才有未来。
            if (firstSlot && useFrameReadiness)
            {
                if (!firstSlotAllowed.IsEmpty && !firstSlotAllowed[index])
                    continue;
            }
            else if (!roll.CanUse(action))
            {
                continue;
            }

            usable[count] = action;
            scores[count] = BardDamageModel.ObjectiveDamage(in state, action, in tuning);
            count++;
        }

        // D4 第二轮：优势模型把第一槽钉在 `argmax_a Q(s,a)` 上。候选面里没有它（节点自己的 oGCD 改了
        // 可用性）时不钉——退回原来的排序，保证这一槽仍有分支。
        var forcedApplied = false;
        if (firstSlot && forcedFirstAction is { } forced)
        {
            for (var candidate = 0; candidate < count; candidate++)
            {
                if (usable[candidate] != forced)
                    continue;
                usable[0] = forced;
                scores[0] = scores[candidate];
                count = 1;
                forcedApplied = true;
                break;
            }
        }

        var written = 0;
        for (var rank = 0; rank < gcdBranches && rank < count; rank++)
        {
            var bestIndex = -1;
            var bestScore = float.NegativeInfinity;
            for (var candidate = 0; candidate < count; candidate++)
            {
                if (taken[candidate] || scores[candidate] <= bestScore)
                    continue;
                bestScore = scores[candidate];
                bestIndex = candidate;
            }

            if (bestIndex < 0)
                break;
            taken[bestIndex] = true;
            destination[written++] = usable[bestIndex];
        }

        // 结构动作永远进候选（"补 DoT 值不值得"必须能被搜到，哪怕它今天的分排在第七）。
        // 钉死第一槽时不追加：否则 IronJaws / Caustic / Stormbite 会绕过 `argmax_a Q` 又回到候选里。
        if (forcedApplied)
            return written;
        Span<BardAction> structural = [BardAction.IronJaws, BardAction.CausticBite, BardAction.Stormbite];
        for (var index = 0; index < structural.Length; index++)
        {
            var action = structural[index];
            var found = false;
            var already = false;
            for (var candidate = 0; candidate < count; candidate++)
            {
                if (usable[candidate] != action)
                    continue;
                found = true;
                for (var rank = 0; rank < written; rank++)
                {
                    if (destination[rank] == action)
                        already = true;
                }

                break;
            }

            if (!found || already)
                continue;
            destination[written++] = action;
        }

        return written;
    }

    /// <summary>
    /// **一个 GCD 槽的 oGCD 集合**（0–2 发，顺序即执行顺序）。<see cref="SongPlanFirst"/> 只回答
    /// "第一发是不是来自 B 的歌轴那一档"，与 <see cref="BardSequenceDecision.SongPlanPick"/> 同义。
    /// </summary>
    public readonly struct OgcdOption
    {
        public OgcdOption(BardAction? first, BardAction? second, int count, bool songPlanFirst)
        {
            First = count >= 1 ? first : null;
            Second = count >= 2 ? second : null;
            Count = count;
            SongPlanFirst = songPlanFirst;
        }

        public BardAction? First { get; }

        public BardAction? Second { get; }

        public int Count { get; }

        public bool SongPlanFirst { get; }

        /// <summary>空集合（这一槽不插 oGCD）。</summary>
        public static OgcdOption Empty => default;
    }

    /// <summary>
    /// 生成一个 GCD 槽的 oGCD **候选集合**（≤ <see cref="MaxOgcdOptions"/> 个，栈上写到
    /// <paramref name="destination"/>，返回个数）。公开是给搜索测试/诊断用，生产只从
    /// <see cref="Decide"/> 进来。**不修改 <paramref name="roll"/>**。
    /// 有结构动作 → {结构动作}、{结构动作 + 边际最高的纯伤害}；没有 → ∅、{最高}、{最高 + 次高}。
    /// 结构动作的资格与顺序与分档贪心逐位相同（歌轴档 → 没歌时的歌 → 到期的爆发开关，档内按
    /// `ObjectiveDamage` 降序）；纯伤害按 **`LeafScore` 边际**排序（先 apply 结构动作，再 apply 它
    /// 自己）。每一档都按 `capacity` 裁：容量 1 时不会生成双发集合。
    /// </summary>
    // ── oGCD 集合枚举（T4b：实现搬到 `BardOgcdOptions`，这里只留公开面的一行转发） ────────────

    /// <summary>叶分口径的显式携带；语义见 <see cref="BardOgcdOptions.LeafContext"/>。</summary>
    private BardOgcdOptions.LeafContext LeafContext => new(_horizonEndMs);

    /// <summary>
    /// 生成一个 GCD 槽的 oGCD **候选集合**（≤ <see cref="MaxOgcdOptions"/> 个，栈上写到
    /// <paramref name="destination"/>，返回个数）。公开是给搜索测试/诊断用，生产只从
    /// <see cref="Decide"/> 进来。**不修改 <paramref name="roll"/>**。
    /// 语义与实现在 <see cref="BardOgcdOptions.Collect"/>（T4b 拆分，判据与顺序未改）。
    /// </summary>
    public int CollectOgcdOptions(
        in BardRollout roll,
        in BardState frame,
        BardControl control,
        in BardTuning tuning,
        long windowStartRelativeMs,
        bool songOnBurst,
        long songWindowStartRelativeMs,
        int capacity,
        Span<OgcdOption> destination) =>
        BardOgcdOptions.Collect(
            in roll, in frame, control, in tuning, LeafContext, windowStartRelativeMs, songOnBurst,
            songWindowStartRelativeMs, capacity, destination);

    // ── 定价与候选资格（T4a：实现搬到 `BardSequenceValuation`，这里只留公开面的一行转发） ──────

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.IronJawsDue"/>。</summary>
    public static bool IronJawsDue(in BardRollout roll, in BardState state, long safetyMs, in BardTuning tuning) =>
        BardSequenceValuation.IronJawsDue(in roll, in state, safetyMs, in tuning);

    /// <summary>一行转发；判据在 <see cref="BardSafetyPolicy.MustRefresh"/>。</summary>
    public static bool IronJawsMustRefresh(in BardRollout roll, in BardState state, long safetyMs) =>
        BardSafetyPolicy.MustRefresh(in roll, in state, safetyMs);

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.PitchPerfectDue"/>。</summary>
    public static bool PitchPerfectDue(in BardRollout roll, in BardTuning tuning) =>
        BardSequenceValuation.PitchPerfectDue(in roll, in tuning);

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.ApexArrowDue"/>。</summary>
    public static bool ApexArrowDue(in BardRollout roll, long windowStartRelativeMs, in BardTuning tuning) =>
        BardSequenceValuation.ApexArrowDue(in roll, windowStartRelativeMs, in tuning);

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.ImmediateDamage"/>。</summary>
    public static float ImmediateDamage(in BardState state, BardAction action) =>
        BardSequenceValuation.ImmediateDamage(in state, action);

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.PartyCredit"/>。</summary>
    public static float PartyCredit(in BardState state, BardAction action, in BardTuning tuning) =>
        BardSequenceValuation.PartyCredit(in state, action, in tuning);

    /// <summary>一行转发；语义与实现在 <see cref="BardSequenceValuation.TerminalStock(in BardRollout, long)"/>。</summary>
    public static double TerminalStock(in BardRollout roll, long horizonEndMs) =>
        BardSequenceValuation.TerminalStock(in roll, horizonEndMs);

    /// <summary>一行转发（终点不截断）。</summary>
    public static double TerminalStock(in BardRollout roll) => BardSequenceValuation.TerminalStock(in roll);

    /// <summary>一行转发（带 P2 的 DoT 估值终点）；语义与实现在 <see cref="BardSequenceValuation.LeafScore(in BardRollout, long)"/>。</summary>
    public static double LeafScore(in BardRollout roll, long horizonEndMs) =>
        BardSequenceValuation.LeafScore(in roll, horizonEndMs);

    // D4：`Utility` 非 null 时叶分 = 已兑现伤害 + V(s)（价值层替换终端存量，不再叠加 DoT 剩余）。
    // D3：`Prices` 非 null 时追加价格项；两个都为 null 时这一行与没有这两层时逐位相同。
    // 两层互斥由训练器 CLI 保证（同给 → 退出码 2），这里只按"价值层优先"写。
    private double LeafScore(in BardRollout roll, int usedGcdSlots)
    {
        if (Utility is { } utility)
            return roll.Damage + utility.Value(in roll, in _frame, _utilityFightEndElapsedMs);
        var score = BardSequenceValuation.LeafScore(in roll, _horizonEndMs);
        return Prices is { } prices ? score + prices.LeafAdjustment(in roll, usedGcdSlots) : score;
    }

    // ── 束的缓冲 ────────────────────────────────────────────────────────────────────

    private void EnsureBuffers(int depth, int beamWidth, int gcdBranches)
    {
        _ = depth;
        // GCD 之前那一段的 oGCD **集合**会让**根节点**就有 `MaxOgcdOptions` 个，束宽比它小时也不能越界。
        var beamCapacity = beamWidth > MaxOgcdOptions ? beamWidth : MaxOgcdOptions;
        // 子节点数上限 = 束宽 × (GCD 分支 + 3 个结构动作) × oGCD 集合数。`CollectOgcdOptions` 目前
        // 最多产出 3 个集合（结构本身 / 结构 + 最优单发 / ∅ + 单发 + 双发），`× MaxOgcdOptions`（4）
        // 正好覆盖"再补一个 Empty"的上界，没有余量也不再需要余量——真加到 5 个集合时这里必须同步。
        // D6：GCD 分支数按设置给（默认 6 = 之前的常量），结构动作恒 3 个。
        var capacity = beamCapacity * (gcdBranches + 3) * MaxOgcdOptions;
        if (_beam.Length < beamCapacity)
            _beam = new Node[beamCapacity];
        if (_next.Length < capacity)
            _next = new Node[capacity];
    }

    private struct Node
    {
        public BardRollout Rollout;
        public BardAction[] Sequence;
        public int Decided;
        public double Score;
        // 第一槽**立刻**兑现的伤害（GCD + 两发 oGCD）。平手时先用它、再落到字典序，见 `NodeComparer`。
        public float FrontLoad;
        public BardAction? FirstOgcd;
        public BardAction? SecondOgcd;
        public bool SongPlanPick;
    }

    // 排序：分数降序 → **第一槽的立刻伤害降序** → 动作序列字典序升序（确定性）→ **oGCD 取法字典序**。
    // 中间那条不是装饰：截断视界里"这一发早打还是晚打"经常分数完全相同，只按字典序时动作序号小
    // 的永远赢（`burst-shot` 0 号 vs `refulgent-arrow` 1 号），鹰眼整场被往后推——实测 lindwurm
    // 辉煌箭 25 发 vs 学习臂 36 发。最后一条是集合枚举的并列：同一 GCD 的多个 oGCD 集合共用序列、
    // 分数与立刻伤害也相同，不钉死的话"插哪两发"取决于 `Array.Sort` 的内部顺序。
    private sealed class NodeComparer : IComparer<Node>
    {
        public static readonly NodeComparer Instance = new();

        public int Compare(Node x, Node y)
        {
            if (x.Score > y.Score)
                return -1;
            if (x.Score < y.Score)
                return 1;
            if (x.FrontLoad > y.FrontLoad)
                return -1;
            if (x.FrontLoad < y.FrontLoad)
                return 1;
            var length = x.Decided < y.Decided ? x.Decided : y.Decided;
            for (var index = 0; index < length; index++)
            {
                var left = (int)x.Sequence[index];
                var right = (int)y.Sequence[index];
                if (left != right)
                    return left < right ? -1 : 1;
            }

            // 最后一条：oGCD 集合按"第一发、第二发的动作序号"升序。空集合（-1）排在前面——
            // 与"拿到同样分数时优先不兑现"一致：零伤害动作的取舍不该由排序算法的内部顺序决定。
            var first = x.FirstOgcd is { } xFirst ? (int)xFirst : -1;
            var otherFirst = y.FirstOgcd is { } yFirst ? (int)yFirst : -1;
            if (first != otherFirst)
                return first < otherFirst ? -1 : 1;
            var second = x.SecondOgcd is { } xSecond ? (int)xSecond : -1;
            var otherSecond = y.SecondOgcd is { } ySecond ? (int)ySecond : -1;
            return second.CompareTo(otherSecond);
        }
    }
}
