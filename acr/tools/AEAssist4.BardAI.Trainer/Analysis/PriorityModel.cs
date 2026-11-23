using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 单副本前瞻模型：把一条**已执行**的决策 时间轴 翻译成期望伤害与逐事件账，不跑世界。
///
/// <para>
/// 它复刻的是世界那本伤害账（<c>SimulatedCombatWorld.Damage</c> / <c>.Effects</c> / <c>.Events</c>）的
/// 结算规则，不是"另一套更聪明的公式"：威力取档读动作落下之前的量谱、直伤乘当下面板、DoT 在施加那一刻锁快照、
/// 跳伤落在全局 3 秒网格上、增伤与发动率都按状态在不在场逐项乘。差别只有一处——诗心的 proc 由世界的
/// proc 脚本决定，时间轴 里看不出来，所以真实回放这条路把观测到的灵魂之声／诗心喂进来（见
/// <see cref="PriorityModelStep"/>）。
/// </para>
/// <para>
/// 保真门：m1s 基线的真实回放里，本模型的**加权威力**（ledger Σ `Potency × Multiplier`）与世界
/// <c>TotalWeightedPotency</c> 的相对误差必须 ≤ 1 %。<c>TotalExpectedDamage</c> 只是模型内部的
/// beam 目标，与世界的对账只走加权威力——训练侧与生产判据同货币。
/// 达不到就是模型缺了一条机制，逐事件账会指出是哪一条——不许靠调系数把总额凑上去。
/// </para>
/// </summary>
internal sealed class PriorityModel
{
    // 灵魂之声上限与"每次获得诗心给多少灵魂之声"都是内容知识，出处是职业包的 `BardGaugeFacts`。
    private const int MaxSoulVoice = BardGaugeFacts.MaxSoulVoice;
    private const int SoulVoicePerRepertoire = BardGaugeFacts.SoulVoicePerRepertoire;

    private readonly PriorityModelProfile _profile;
    private readonly IReadOnlyList<SimulatedActionSpec> _actions;
    private readonly Dictionary<uint, SimulatedActionSpec> _specs;
    private readonly IReadOnlyList<SimulatedDamageModifier> _damageModifiers;
    private readonly IReadOnlyList<SimulatedRateModifier> _rateModifiers;
    private readonly IReadOnlyList<SimulatedPotencyScaling> _potencyScalings;
    private readonly IReadOnlyList<SimulatedLinearPotencyScaling> _linearScalings;
    private readonly IReadOnlyList<SimulatedHitScaling> _hitScalings;

    // 当前挂着的状态（自己身上的 buff 与目标身上的 DoT 共处一张表：模型只有玩家一个施加者）。
    private readonly Dictionary<uint, StatusRuntime> _statuses = new();
    private readonly List<PriorityModelLedgerEntry> _ledger = new(1_024);

    // 每一条状态窗口都记一份（施加/刷新的时刻 + 时长）：只用来与世界的状态时间轴对账，不参与结算。
    // 键是"当前那一段"在 `_windows` 里的下标：被提前消耗或到期时要把它截断到真正结束的那一刻。
    private readonly List<PriorityStatusWindow> _windows = new(256);
    private readonly Dictionary<uint, int> _openWindow = new();

    private int _soulVoice;
    private int _repertoire;
    private BardSong _activeSong;
    private long _songExpiresAtMs;

    // 歌的 proc 网格（-1 = 没有在跑的歌）：只在搜索那侧用"必给"补齐，真实回放那侧量谱读数由决策日志钉住。
    private long _songProcAtMs = -1;
    private BardCoda _coda1;
    private BardCoda _coda2;
    private BardCoda _coda3;
    private double _total;

    // 已经走到哪一刻：前向转移与整条 时间轴 走的是同一条状态机，只差"谁在推进时间"。
    private long _cursorAtMs;

    // 鹰眼 proc 脚本：这是全场伤害里唯一无法从 时间轴 推出来的运气。世界用同一份脚本裁决
    // （`ScenarioRunner` 里 `ProcScriptDeriver.Derive(parse.Actions)`），模型照抄，逐发对齐。
    private readonly Dictionary<uint, int> _useOrdinals = new();
    private int _weaponUses;

    /// <summary>这一步的鹰眼授予判定要用到的脚本（null = 不建模，一律不给）。</summary>
    internal SimulatedProcScript? ProcScript { get; set; }

    /// <summary>按口径与事实表造模型：所有动作/增伤/发动率/取档声明都从职业包读，不在训练器里另写一份。</summary>
    /// <param name="profile">这场战斗的口径。</param>
    public PriorityModel(PriorityModelProfile profile)
        : this(
            profile,
            BardActionTable.Actions,
            BardActionTable.BardDamageModifiers,
            BardActionTable.BardRateModifiers,
            BardActionTable.BardPotencyScalings,
            BardActionTable.BardLinearPotencyScalings,
            BardActionTable.BardHitScalings)
    {
    }

    /// <summary>显式注入事实表：合成战斗的单元测试用它把小场景钉死，不依赖整张表。</summary>
    public PriorityModel(
        PriorityModelProfile profile,
        IReadOnlyList<SimulatedActionSpec> actions,
        IReadOnlyList<SimulatedDamageModifier> damageModifiers,
        IReadOnlyList<SimulatedRateModifier> rateModifiers,
        IReadOnlyList<SimulatedPotencyScaling> potencyScalings,
        IReadOnlyList<SimulatedLinearPotencyScaling> linearScalings,
        IReadOnlyList<SimulatedHitScaling> hitScalings)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        ArgumentNullException.ThrowIfNull(actions);
        _actions = actions;
        _damageModifiers = damageModifiers ?? [];
        _rateModifiers = rateModifiers ?? [];
        _potencyScalings = potencyScalings ?? [];
        _linearScalings = linearScalings ?? [];
        _hitScalings = hitScalings ?? [];

        _specs = new Dictionary<uint, SimulatedActionSpec>(actions.Count);
        for (var index = 0; index < actions.Count; index++)
            _specs[actions[index].ActionId] = actions[index];
    }

    /// <summary>这场战斗的口径。</summary>
    public PriorityModelProfile Profile => _profile;

    /// <summary>
    /// 额外 DoT 宿主：给定状态与时刻，返回除主目标外还有几个宿主挂着它（不发则只有主目标一份）。
    ///
    /// <para>
    /// 模型的 时间轴 没有目标列，多目标 DoT 的第二份伤害推不出来；真实回放这条路径把世界的状态时间轴
    /// （<see cref="PriorityObservedTimeline"/>）接在这里，逐跳按观测到的存活期补行。搜索那侧不接这个钩子，
    /// 只用 <see cref="PriorityModelProfile.DotHosts"/> 这个常数（偏乐观的一侧），差别写进报告。
    /// </para>
    /// </summary>
    internal Func<uint, long, IReadOnlyList<PriorityDamageSnapshot>>? ExtraDotHosts { get; set; }

    /// <summary>到这一刻为止累计的期望伤害（beam 的节点评分用它）。</summary>
    internal double TotalAccumulated => _total;

    /// <summary>
    /// 期末存量再截一刀：只数到 <paramref name="horizonEndMs"/> 为止还跳得到的 DoT。
    ///
    /// <para>
    /// 前向 rollout 的 horizon 只有 8 个 GCD，若把"续上之后到过期为止"的整段跳伤都折进分数，
    /// 续毒会同时抬高 <see cref="TotalAccumulated"/>（horizon 内）与存量（horizon 外）——
    /// 同一批跳被记两次、而且第二次是白得的，于是铁颚箭在模型里永远划算。评分只数到 horizon 末端，
    /// 存量与直伤各算一次。
    /// </para>
    /// </summary>
    internal double DotStockUntil(long horizonEndMs) => DotStock(horizonEndMs);

    /// <summary>模型里登记的全部动作规格（rollout 建复唱表、判车道用）。</summary>
    internal IReadOnlyList<SimulatedActionSpec> Actions => _actions;

    /// <summary>模型当前停在哪一刻（rollout 从真实状态起步时用它算复唱剩余）。</summary>
    internal long CursorAtMs => _cursorAtMs;

    /// <summary>
    /// 此刻还挂着的 DoT 还能跳多少（beam 的目标函数要加这一项）。
    ///
    /// <para>
    /// 与世界的 <c>RemainingDotExpectedDamage</c> 同口径：从当下这一刻往后数，数到 DoT 到期与战斗结束的较早者。
    /// </para>
    /// </summary>
    /// <param name="atMs">量这一笔存量的时刻。</param>
    internal double DotStockAtCurrent(long atMs) => DotStockAt(atMs);

    /// <summary>
    /// 复制一份模型：口径与事实表共享，可变状态（状态表、量谱、累计伤害）各自一份。
    ///
    /// <para>
    /// beam 的每个分支都要一份独立状态，但不需要分支自己的逐事件账（账只在最终那条路径上重放一遍），
    /// 所以这份副本刻意不复制 ledger。
    /// </para>
    /// </summary>
    internal PriorityModel Fork()
    {
        var clone = new PriorityModel(
            _profile,
            _actions,
            _damageModifiers,
            _rateModifiers,
            _potencyScalings,
            _linearScalings,
            _hitScalings)
        {
            _soulVoice = _soulVoice,
            _repertoire = _repertoire,
            _activeSong = _activeSong,
            _songExpiresAtMs = _songExpiresAtMs,
            _songProcAtMs = _songProcAtMs,
            _coda1 = _coda1,
            _coda2 = _coda2,
            _coda3 = _coda3,
            _total = _total,
            _cursorAtMs = _cursorAtMs,
            ExtraDotHosts = ExtraDotHosts,
            ProcScript = ProcScript,
            _weaponUses = _weaponUses
        };

        foreach (var pair in _useOrdinals)
            clone._useOrdinals[pair.Key] = pair.Value;

        foreach (var pair in _statuses)
            clone._statuses[pair.Key] = pair.Value;
        return clone;
    }

    /// <summary>
    /// 把模型拨到"从这一刻的真实局面出发"：量谱、歌、尾声、身上状态与目标 DoT 的剩余全部按读数重建。
    ///
    /// <para>
    /// rollout 只能从当帧可观测的状态起步（这是 receding horizon 与固定计划表的根本区别）：
    /// 这里只吃量谱读数与状态剩余，不吃任何未来信息；DoT 的快照按**现在**的增伤与命中率重算，
    /// 因为世界在刷新时会重锁快照，rollout 也不需要知道上一次施加时的旧快照。
    /// </para>
    /// </summary>
    /// <param name="seed">这一刻的状态读数。</param>
    internal void Restore(in PriorityModelSeed seed)
    {
        _statuses.Clear();
        _windows.Clear();
        _openWindow.Clear();

        _cursorAtMs = seed.AtMs;
        _soulVoice = Math.Clamp(seed.SoulVoice, 0, MaxSoulVoice);
        _activeSong = seed.Song;
        _repertoire = Math.Clamp(seed.Repertoire, 0, MaxRepertoireFor(seed.Song));
        _songExpiresAtMs = seed.SongRemainingMs > 0 ? seed.AtMs + seed.SongRemainingMs : -1;
        _songProcAtMs = seed.Song == BardSong.None ? -1 : seed.AtMs + BardGaugeFacts.SongProcIntervalMs;
        _coda1 = seed.CodaCount >= 1 ? BardCoda.Mage : BardCoda.None;
        _coda2 = seed.CodaCount >= 2 ? BardCoda.Army : BardCoda.None;
        _coda3 = seed.CodaCount >= 3 ? BardCoda.Wanderer : BardCoda.None;

        // 用过的次数要接着世界的序号走：鹰眼脚本按"第几发"裁决，从 0 重数会把 proc 判反。
        _useOrdinals.Clear();
        for (var index = 0; index < seed.Uses.Count; index++)
        {
            var use = seed.Uses[index];
            if (use.Uses > 0)
                _useOrdinals[use.ActionId] = use.Uses;
        }

        _weaponUses = Math.Max(0, seed.WeaponUses);

        for (var index = 0; index < seed.Statuses.Count; index++)
        {
            var status = seed.Statuses[index];
            if (status.RemainingMs <= 0)
                continue;

            _windows.Add(new PriorityStatusWindow(status.StatusId, seed.AtMs, seed.AtMs + status.RemainingMs, status.Stacks));
            _openWindow[status.StatusId] = _windows.Count - 1;

            if (status.DotPotency > 0)
            {
                var rates = CurrentHitRates();
                _statuses[status.StatusId] = new StatusRuntime
                {
                    StatusId = status.StatusId,
                    ExpiresAtMs = seed.AtMs + status.RemainingMs,
                    Stacks = status.Stacks,
                    IsDot = true,
                    Potency = status.DotPotency,
                    Multiplier = DamageMultiplierAt(seed.AtMs),
                    CriticalHitRate = rates.CriticalHitRate,
                    CriticalHitMultiplier = rates.CriticalHitMultiplier,
                    DirectHitRate = rates.DirectHitRate,
                    DirectHitMultiplier = rates.DirectHitMultiplier,
                    NextTickAtMs = NextDotTickAfter(seed.AtMs)
                };
                continue;
            }

            _statuses[status.StatusId] = new StatusRuntime
            {
                StatusId = status.StatusId,
                ExpiresAtMs = seed.AtMs + status.RemainingMs,
                Stacks = status.Stacks,
                IsDot = false
            };
        }
    }

    // 严格晚于 atMs 的第一跳（世界那侧的 DoT 是全局网格，落在网格上的那一跳已经结算过了）。
    private long NextDotTickAfter(long atMs)
    {
        var interval = Math.Max(1, _profile.DotTickIntervalMs);
        var offset = ((atMs + _profile.DotTickPhaseMs) % interval + interval) % interval;
        return atMs + (offset == 0 ? interval : interval - offset);
    }

    /// <summary>落一条动作（beam 的前向转移用）：不做整条 时间轴 的校验，只保证时刻不倒退。</summary>
    /// <param name="step">这一条动作。</param>
    internal void Step(in PriorityModelStep step)
    {
        if (step.AtMs < _cursorAtMs)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"priority model cannot step backwards: {step.AtMs} ms after {_cursorAtMs} ms."));
        }

        if (!_specs.TryGetValue(step.ActionId, out var spec))
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"priority model does not know action {step.ActionId}."));
        }

        AdvanceTo(step.AtMs);
        _cursorAtMs = step.AtMs;
        Execute(spec, step);
    }

    /// <summary>
    /// 把歌的 proc 补到这一刻：每 3 s 一次，一次给一层诗心（随之 +5 灵魂之声）。
    ///
    /// <para>
    /// 这是**搜索侧**的约定，不是在复刻随机：世界在声明了 proc 脚本时按 5 次里给 4 次判，
    /// 具体哪几次给只有回放时才知道，所以求解按"每跳都给"前推（对诗心与灵魂之声是偏乐观的一侧），
    /// 回放时再用量谱真实读数把每次决策重新过滤一遍。真实回放的保真那条路径不调用它：
    /// 那里的灵魂之声/诗心来自 <c>RoutineHost.DecisionLog</c> 的观测值。
    /// </para>
    /// </summary>
    /// <param name="atMs">补到哪一刻。</param>
    internal void GrantSongProcs(long atMs)
    {
        if (_songProcAtMs <= 0 || _activeSong == BardSong.None)
            return;

        var limit = _songExpiresAtMs >= 0 ? Math.Min(atMs, _songExpiresAtMs) : atMs;
        while (_songProcAtMs > 0 && _songProcAtMs <= limit)
        {
            _repertoire = Math.Clamp(_repertoire + 1, 0, MaxRepertoireFor(_activeSong));
            _soulVoice = Math.Clamp(_soulVoice + SoulVoicePerRepertoire, 0, MaxSoulVoice);
            _songProcAtMs += BardGaugeFacts.SongProcIntervalMs;
        }
    }

    /// <summary>这个动作的可用性前提此刻成立吗（beam 用它筛分支，判据与世界同一份条件词汇）。</summary>
    /// <param name="actionId">技能表 id。</param>
    internal bool PreconditionsMet(uint actionId)
    {
        if (!_specs.TryGetValue(actionId, out var spec))
            return false;
        if (spec.Preconditions is not { Count: > 0 } conditions)
            return true;
        for (var index = 0; index < conditions.Count; index++)
        {
            if (!ConditionMet(conditions[index]))
                return false;
        }

        return true;
    }

    /// <summary>此刻的量谱读数（beam 观察状态用）：灵魂之声、诗心、活动歌、尾声种类数。</summary>
    internal (int SoulVoice, int Repertoire, int ActiveSong, int CodaCount) GaugeState =>
        (_soulVoice, _repertoire, (int)_activeSong, CodaCount);

    /// <summary>此刻还挂着这条状态吗（beam 判断 DoT 剩余/增伤在场）。</summary>
    /// <param name="statusId">状态 id。</param>
    internal bool OwnsStatus(uint statusId) => _statuses.ContainsKey(statusId);

    /// <summary>这条状态还剩多少毫秒（没挂或没有到期时刻给 0）：beam 用它判"该不该续 DoT"。</summary>
    /// <param name="statusId">状态 id。</param>
    internal long StatusRemainingAt(uint statusId) =>
        _statuses.TryGetValue(statusId, out var runtime) && runtime.ExpiresAtMs >= 0
            ? Math.Max(0, runtime.ExpiresAtMs - _cursorAtMs)
            : 0;

    /// <summary>模型自己记的每一条状态窗口（施加/刷新的时刻 + 时长），用来与世界的状态时间轴逐条对账。</summary>
    internal IReadOnlyList<PriorityStatusWindow> StatusWindows => _windows;

    /// <summary>这一刻的读数快照：累计伤害 + 期末 DoT 存量 + 量谱状态（beam 节点评分与终局判定用）。</summary>
    /// <param name="atMs">量存的时刻。</param>
    public PriorityModelResult Snapshot(long atMs) => new(
        _total,
        DotStockAt(atMs),
        _ledger,
        _soulVoice,
        _repertoire,
        CodaCount,
        (int)_activeSong);

    /// <summary>
    /// 跑完一条 时间轴 并给账。
    ///
    /// <para>
    /// 时间轴 必须按时刻升序；顺序错了直接抛 <see cref="InvalidDataException"/>（静默排序会把"同一毫秒内
    /// 谁先谁后"这件事藏起来，而那正是 DoT 快照与增伤窗的边界）。
    /// </para>
    /// </summary>
    /// <param name="steps">已执行的决策序列。</param>
    public PriorityModelResult Run(IReadOnlyList<PriorityModelStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var previousAtMs = 0L;
        var lastStepAtMs = 0L;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            if (step.AtMs < previousAtMs)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"priority timeline is not ascending: step {index} is at {step.AtMs} ms after {previousAtMs} ms."));
            }

            if (!_specs.TryGetValue(step.ActionId, out var spec))
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"priority timeline step {index} uses action {step.ActionId}, which is not in the bard action table."));
            }

            previousAtMs = step.AtMs;
            lastStepAtMs = step.AtMs;
            AdvanceTo(step.AtMs);
            _cursorAtMs = step.AtMs;
            Execute(spec, step);
        }

        // 期末存量要在"最后一条决策之后"的那一刻量：那是 beam 的决策视野末端。
        var remaining = DotStockAt(lastStepAtMs);
        AdvanceTo(_profile.FightEndMs);
        _cursorAtMs = Math.Max(_cursorAtMs, _profile.FightEndMs);

        return new PriorityModelResult(
            _total,
            remaining,
            _ledger,
            _soulVoice,
            _repertoire,
            CodaCount,
            (int)_activeSong);
    }

    // 当前尾声种类数（0..3）：光明神的最终乐章按它给增伤层数与返场余音的威力档。
    private int CodaCount
    {
        get
        {
            var count = 0;
            if (_coda1 != BardCoda.None)
                count++;
            if (_coda2 != BardCoda.None)
                count++;
            if (_coda3 != BardCoda.None)
                count++;
            return count;
        }
    }

    // 把时间推进到 atMs：结算这段时间里落下的 DoT 跳、清掉到期的状态与战歌。
    //
    // 顺序与世界一致：DoT 跳是离散事件，先于这一刻的提交结算；刷新会把旧实例的后续跳整段丢掉
    // （世界按 instanceId 找状态，找不到就跳过），所以这里必须在刷新之前把旧实例的跳结完。
    private void AdvanceTo(long atMs)
    {
        var horizon = Math.Min(atMs, _profile.FightEndMs);

        // 值改写不增删键，枚举器不会失效；增删集中到下面的 `expired` 那一趟。
        foreach (var pair in _statuses)
        {
            var runtime = pair.Value;
            if (!runtime.IsDot)
                continue;

            while (runtime.NextTickAtMs > 0 && runtime.NextTickAtMs <= horizon)
            {
                if (runtime.ExpiresAtMs >= 0 && runtime.NextTickAtMs > runtime.ExpiresAtMs)
                    break;
                RecordTick(runtime, runtime.NextTickAtMs);
                runtime.NextTickAtMs += _profile.DotTickIntervalMs;
            }

            _statuses[pair.Key] = runtime;
        }

        List<uint>? expired = null;
        foreach (var pair in _statuses)
        {
            // 到期移除：窗口在真正的到期时刻截断，不是"发现到期的那一步末尾"。
            if (pair.Value.ExpiresAtMs >= 0 && pair.Value.ExpiresAtMs < horizon)
                (expired ??= []).Add(pair.Key);
        }

        if (expired is not null)
        {
            for (var index = 0; index < expired.Count; index++)
            {
                CloseWindow(expired[index], _statuses[expired[index]].ExpiresAtMs);
                _statuses.Remove(expired[index]);
            }
        }

        if (_activeSong != BardSong.None && _songExpiresAtMs >= 0 && _songExpiresAtMs < horizon)
        {
            _activeSong = BardSong.None;
            _repertoire = 0;
            _songProcAtMs = -1;
        }
    }

    // 一条动作落地的全部后果，顺序与世界 `TryUseActionCore` 相同：
    // 量谱效果 → 状态施加 → 累积规则 → 直伤 → 消耗。
    //
    // 威力与段数读的是 castGauge（动作落下之前的量谱）：绝峰箭会把灵魂之声打空，用之后的读数会算成 140。
    private void Execute(in SimulatedActionSpec spec, in PriorityModelStep step)
    {
        if (step.SoulVoice >= 0)
            _soulVoice = Math.Clamp(step.SoulVoice, 0, MaxSoulVoice);
        if (step.Repertoire >= 0)
            _repertoire = Math.Clamp(step.Repertoire, 0, MaxRepertoireFor(_activeSong));

        var gauge = new GaugeSnapshot(_soulVoice, _repertoire, _activeSong, CodaCount, SongRemainingAt(step.AtMs));

        // 提交序号与世界同口径：`useOrdinal` 数"这个动作自己第几次提交"（1-based），
        // 武器技能另有一个全局序号给 `HawksEyeAfterWeaponUse` 通道用。
        var useOrdinal = _useOrdinals.TryGetValue(spec.ActionId, out var used) ? used + 1 : 1;
        _useOrdinals[spec.ActionId] = useOrdinal;
        var weaponUseOrdinal = spec.Kind == SimulatedActionKind.Gcd ? ++_weaponUses : 0;

        ApplyGaugeEffects(spec, step.AtMs);
        ApplyStatuses(spec, gauge, step.AtMs, useOrdinal, weaponUseOrdinal);

        var potency = ResolvePotency(spec, gauge);
        var hits = ResolveHits(spec, gauge);
        if (potency > 0)
        {
            var multiplier = DamageMultiplierAt(step.AtMs);
            var rates = CurrentHitRates();
            for (var hit = 0; hit < hits; hit++)
            {
                Record(new PriorityModelLedgerEntry(
                    step.AtMs,
                    spec.ActionId,
                    false,
                    potency,
                    multiplier,
                    rates.CriticalHitRate,
                    rates.DirectHitRate,
                    Expected(potency, multiplier, rates, false)));
            }
        }

        ConsumeStatuses(spec, step.AtMs);
    }

    // 量谱效果。诗人的三条：Set 活动歌（同时给尾声、诗心归零）、Add 灵魂之声、Add 诗心、ClearCodas。
    private void ApplyGaugeEffects(in SimulatedActionSpec spec, long atMs)
    {
        if (spec.GaugeEffects is not { Count: > 0 } effects)
            return;

        for (var index = 0; index < effects.Count; index++)
        {
            var effect = effects[index];
            if (effect.Condition is { } condition && !ConditionMet(condition))
                continue;

            switch (effect.Kind)
            {
                case SimulatedGaugeEffectKind.Set when effect.Field.Id == SimulatedGaugeFieldId.ActiveSong:
                    _activeSong = (BardSong)effect.Value;
                    _songExpiresAtMs = effect.DurationMs > 0 ? atMs + effect.DurationMs : -1;
                    // 歌的 proc 从开歌那一刻重新起算（世界按 `_songElapsedMs` 每 3 s 判一次）。
                    _songProcAtMs = atMs + BardGaugeFacts.SongProcIntervalMs;
                    // 换歌就是重新起攒：诗心归零，同时按歌给一条尾声（官方词条）。
                    _repertoire = 0;
                    AddCoda(CodaFor(_activeSong));
                    break;

                case SimulatedGaugeEffectKind.Add when effect.Field.Id == SimulatedGaugeFieldId.SoulVoice:
                    _soulVoice = Math.Clamp(_soulVoice + effect.Delta, 0, MaxSoulVoice);
                    break;

                case SimulatedGaugeEffectKind.Add when effect.Field.Id == SimulatedGaugeFieldId.Repertoire:
                    if (effect.Delta > 0)
                    {
                        _repertoire = Math.Clamp(
                            _repertoire + effect.Delta, 0, MaxRepertoireFor(_activeSong));
                        // 灵魂之声特性（80 级）：每获得一层诗心 +5 灵魂之声。
                        _soulVoice = Math.Clamp(
                            _soulVoice + SoulVoicePerRepertoire * effect.Delta, 0, MaxSoulVoice);
                    }
                    else
                    {
                        _repertoire = Math.Clamp(
                            _repertoire + effect.Delta, 0, MaxRepertoireFor(_activeSong));
                    }

                    break;

                case SimulatedGaugeEffectKind.ClearCodas:
                    _coda1 = BardCoda.None;
                    _coda2 = BardCoda.None;
                    _coda3 = BardCoda.None;
                    break;
            }
        }
    }

    // 状态施加：条件、RefreshOnly、层数（可以按量谱取），DoT 在施加这一刻拍快照并排下第一条跳。
    //
    // 脚本化 proc（鹰眼 3861）不建模：时间轴 里看不出世界这一发有没有真给。它不造成伤害，
    // 唯一的外溢是"同一时刻 3861 与 128 都在时，辉煌箭先吃 3861"这条消耗顺序——记在报告的已知残差里。
    private void ApplyStatuses(in SimulatedActionSpec spec, in GaugeSnapshot gauge, long atMs, int useOrdinal, int weaponUseOrdinal)
    {
        if (spec.AppliedStatuses is not { Count: > 0 } statuses)
            return;

        for (var index = 0; index < statuses.Count; index++)
        {
            var status = statuses[index];
            // 脚本化的 proc（鹰眼）按脚本逐发裁决；没脚本就是不给（不拿概率去猜）。
            if (status.Proc != SimulatedProcKind.None && !ProcAllows(spec.ActionId, useOrdinal, weaponUseOrdinal))
                continue;
            // 状态的条件读**动作落下之前**那份量谱（世界 `ShouldApplyStatus(..., castGauge)`）：
            // 绝峰箭自己会把灵魂之声打空，用之后的读数判「≥ 80 才给爆破箭窗口」就永远不成立。
            if (status.Condition is { } condition && !ConditionMetFor(gauge, condition))
                continue;
            if (status.RefreshOnly && !OwnsStatusWithGrace(status.StatusId, atMs))
                continue;

            var stacks = status.StacksFromGauge.Id != SimulatedGaugeFieldId.None
                ? Math.Clamp(gauge.ValueOf(status.StacksFromGauge.Id), 1, byte.MaxValue)
                : status.Stacks;

            _windows.Add(new PriorityStatusWindow(status.StatusId, atMs, atMs + status.DurationMs, stacks));
            _openWindow[status.StatusId] = _windows.Count - 1;

            if (status.Potency > 0)
            {
                // DoT：快照 = 施加那一刻的增伤倍率 + 发动率/倍率（世界 `RuntimeFor` 同一份）。
                var multiplier = DamageMultiplierAt(atMs);
                var rates = CurrentHitRates();
                _statuses[status.StatusId] = new StatusRuntime
                {
                    StatusId = status.StatusId,
                    ExpiresAtMs = atMs + status.DurationMs,
                    Stacks = stacks,
                    IsDot = true,
                    Potency = status.Potency,
                    Multiplier = multiplier,
                    CriticalHitRate = rates.CriticalHitRate,
                    CriticalHitMultiplier = rates.CriticalHitMultiplier,
                    DirectHitRate = rates.DirectHitRate,
                    DirectHitMultiplier = rates.DirectHitMultiplier,
                    NextTickAtMs = NextDotTickAt(atMs)
                };
                continue;
            }

            _statuses[status.StatusId] = new StatusRuntime
            {
                StatusId = status.StatusId,
                ExpiresAtMs = atMs + status.DurationMs,
                Stacks = stacks,
                IsDot = false
            };
        }
    }

    // 鹰眼这一发到底给不给：与世界的 `ProcAllows` 同一套判据（脚本化那一侧）。
    //
    // 没有脚本时模型一律不给——用概率去猜会让"模型以为有鹰眼"的计划在回放时被整条拒掉。
    private bool ProcAllows(uint actionId, int useOrdinal, int weaponUseOrdinal)
    {
        if (ProcScript is not { } script)
            return false;

        if (script.HawksEyeEvidence == SimulatedProcEvidence.GrantObserved)
        {
            return script.HawksEyeAfterActionUse.Count > 0
                && script.HawksEyeAfterActionUse.TryGetValue(actionId, out var observed)
                && observed.Contains(useOrdinal);
        }

        if (script.HawksEyeAfterActionUse.Count > 0
            && script.HawksEyeAfterActionUse.TryGetValue(actionId, out var ordinals))
        {
            return ordinals.Contains(useOrdinal);
        }

        if (script.HawksEyeAfterActionUse.Count > 0 || script.HawksEyeAfterWeaponUse.Count > 0)
            return script.HawksEyeAfterWeaponUse.Contains(weaponUseOrdinal);

        return false;
    }

    // 消耗：按列表顺序移除，`ConsumeOnlyFirstAvailableStatus` 时只吃第一条存在的。
    private void ConsumeStatuses(in SimulatedActionSpec spec, long atMs)
    {
        if (spec.ConsumedStatuses is not { Count: > 0 } consumed)
            return;

        for (var index = 0; index < consumed.Count; index++)
        {
            var statusId = consumed[index];
            if (!_statuses.ContainsKey(statusId))
                continue;
            CloseWindow(statusId, atMs);
            _statuses.Remove(statusId);
            if (spec.ConsumeOnlyFirstAvailableStatus)
                return;
        }
    }

    // 把这条状态当前那一段窗口截断到 atMs（提前消耗/到期）；已经更早就结束的段不动。
    private void CloseWindow(uint statusId, long atMs)
    {
        if (!_openWindow.Remove(statusId, out var slot))
            return;
        var window = _windows[slot];
        if (atMs < window.EndMs)
            _windows[slot] = window with { EndMs = Math.Max(window.StartMs, atMs) };
    }

    // 这一发直伤的增伤倍率：逐条修正相乘（条件不成立 / 状态不在场 → 不乘），末尾乘队伍支援窗。
    private double DamageMultiplierAt(long atMs)
    {
        var multiplier = 1d;
        for (var index = 0; index < _damageModifiers.Count; index++)
        {
            var modifier = _damageModifiers[index];
            if (modifier.Condition is { } condition && !ConditionMet(condition))
                continue;
            if (modifier.StatusId == 0)
            {
                multiplier *= modifier.Multiplier;
                continue;
            }

            if (!_statuses.TryGetValue(modifier.StatusId, out var runtime))
                continue;
            multiplier *= modifier.Multiplier + modifier.PerStackBonus * Math.Max(1, runtime.Stacks);
        }

        return multiplier * _profile.PartySupportMultiplier(atMs);
    }

    // 当下的发动率/倍率：基准 + 所有成立的条件增益，钳到 [0, 1]。
    private Rates CurrentHitRates()
    {
        var critical = _profile.CriticalHitRate;
        var direct = _profile.DirectHitRate;
        for (var index = 0; index < _rateModifiers.Count; index++)
        {
            var modifier = _rateModifiers[index];
            if (!ConditionMet(modifier.Condition))
                continue;
            critical += modifier.CriticalHitRateBonus;
            direct += modifier.DirectHitRateBonus;
        }

        return new Rates(
            Math.Clamp(critical, 0, 1),
            _profile.CriticalHitMultiplier,
            Math.Clamp(direct, 0, 1),
            _profile.DirectHitMultiplier);
    }

    // 期望伤害：与世界的公式逐项相同（威力 × 倍率 × 信念 × 暴击期望 × 直击期望，DoT 再乘速度）。
    private double Expected(double potency, double multiplier, in Rates rates, bool isDot)
    {
        var expected = potency
            * multiplier
            * _profile.DeterminationMultiplier
            * (1 + rates.CriticalHitRate * (rates.CriticalHitMultiplier - 1))
            * (1 + rates.DirectHitRate * (rates.DirectHitMultiplier - 1));
        return isDot ? expected * _profile.DotSpeedMultiplier : expected;
    }

    // 分段威力：线性形式先查（绝峰箭），再按档取第一个成立的条件，都不成立退回固定威力。
    private double ResolvePotency(in SimulatedActionSpec spec, in GaugeSnapshot gauge)
    {
        for (var index = 0; index < _linearScalings.Count; index++)
        {
            var scaling = _linearScalings[index];
            if (scaling.ActionId != spec.ActionId)
                continue;
            var value = gauge.ValueOf(scaling.Field.Id);
            if (value >= scaling.FieldBase)
                return scaling.PotencyAtBase + scaling.PotencyPerPoint * (value - scaling.FieldBase);
        }

        for (var index = 0; index < _potencyScalings.Count; index++)
        {
            var scaling = _potencyScalings[index];
            if (scaling.ActionId != spec.ActionId)
                continue;
            for (var tierIndex = 0; tierIndex < scaling.Tiers.Count; tierIndex++)
            {
                if (ConditionMetFor(gauge, scaling.Tiers[tierIndex].Condition))
                    return scaling.Tiers[tierIndex].Potency;
            }
        }

        return spec.Potency;
    }

    // 分段段数：同一份判据，都不成立按 1 段。
    private int ResolveHits(in SimulatedActionSpec spec, in GaugeSnapshot gauge)
    {
        for (var index = 0; index < _hitScalings.Count; index++)
        {
            var scaling = _hitScalings[index];
            if (scaling.ActionId != spec.ActionId)
                continue;
            for (var tierIndex = 0; tierIndex < scaling.Tiers.Count; tierIndex++)
            {
                if (ConditionMetFor(gauge, scaling.Tiers[tierIndex].Condition))
                    return scaling.Tiers[tierIndex].Hits;
            }
        }

        return 1;
    }

    // 取档判据读的是**动作落下之前**那份量谱（世界 `ResolvePotency(spec, castGauge)` 的同一件事）。
    //
    // 只把量谱类条件换成快照读数，状态类条件仍读当下一份状态表：世界在解析威力时状态表也还没被这次
    // 提交改过（量谱效果先改量谱，状态在威力之前施加），两边一致。
    private bool ConditionMetFor(in GaugeSnapshot gauge, in SimulatedActionCondition condition) => condition.Kind switch
    {
        SimulatedConditionKind.OwnsStatusOrGaugeAtLeast =>
            _statuses.ContainsKey(condition.StatusId) || gauge.ValueOf(condition.Field.Id) >= condition.Value,
        SimulatedConditionKind.GaugeAtLeast => gauge.ValueOf(condition.Field.Id) >= condition.Value,
        SimulatedConditionKind.GaugeEquals => gauge.ValueOf(condition.Field.Id) == condition.Value,
        SimulatedConditionKind.GaugeNotEquals => gauge.ValueOf(condition.Field.Id) != condition.Value,
        _ => ConditionMet(condition)
    };

    // 条件判定：与世界 `ConditionMet` 同一个词汇表（状态有无/层数、量谱字段比较）。
    private bool ConditionMet(in SimulatedActionCondition condition) => condition.Kind switch
    {
        SimulatedConditionKind.OwnsStatus => _statuses.ContainsKey(condition.StatusId),
        SimulatedConditionKind.LacksStatus => !_statuses.ContainsKey(condition.StatusId),
        SimulatedConditionKind.OwnsStatusWithStacks =>
            _statuses.TryGetValue(condition.StatusId, out var stacked) && stacked.Stacks >= condition.Value,
        SimulatedConditionKind.OwnsAnyStatus =>
            _statuses.ContainsKey(condition.StatusId) || _statuses.ContainsKey((uint)condition.Value),
        SimulatedConditionKind.OwnsStatusOrGaugeAtLeast =>
            _statuses.ContainsKey(condition.StatusId) || GaugeValue(condition.Field.Id) >= condition.Value,
        SimulatedConditionKind.GaugeAtLeast => GaugeValue(condition.Field.Id) >= condition.Value,
        SimulatedConditionKind.GaugeEquals => GaugeValue(condition.Field.Id) == condition.Value,
        SimulatedConditionKind.GaugeNotEquals => GaugeValue(condition.Field.Id) != condition.Value,
        _ => false
    };

    // 量谱字段读数：模型只维护诗人这五个（其余字段读 0，与"这个世界没有这个字段"同义）。
    private int GaugeValue(SimulatedGaugeFieldId field) => field switch
    {
        SimulatedGaugeFieldId.ActiveSong => (int)_activeSong,
        SimulatedGaugeFieldId.SoulVoice => _soulVoice,
        SimulatedGaugeFieldId.Repertoire => _repertoire,
        SimulatedGaugeFieldId.CodaCount => CodaCount,
        _ => 0
    };

    // 歌剩余时长（毫秒）：没有歌或歌已到期给 0。beam 用它判"再不打绝峰箭就浪费了"。
    internal int SongRemainingAt(long atMs) =>
        _activeSong == BardSong.None || _songExpiresAtMs < 0 ? 0 : (int)Math.Max(0, _songExpiresAtMs - atMs);

    // DoT 的第一条跳：全局 3 秒网格上严格晚于 atMs 的那一点（世界 `NextDotTickAt` 同一判据）。
    //
    // 网格是绝对的（`t ≡ -phase (mod interval)`），不是"施加后每 3 秒"：世界用当前相位算下一跳，
    // 所以刷新在任意时刻都会把下一跳重新对到同一条网格上。按"atMs + (interval - phase)"写会在
    // atMs 不落在网格上时把整条链平移一个相位差（差 2.5 秒量级），逐事件账会立刻看出时刻对不上。
    private long NextDotTickAt(long atMs)
    {
        var interval = _profile.DotTickIntervalMs;
        if (interval <= 0)
            return atMs;
        var phase = _profile.DotTickPhaseMs;
        var remainder = ((atMs + phase) % interval + interval) % interval;
        var delta = remainder == 0 ? interval : interval - remainder;
        return atMs + delta;
    }

    // Iron Jaws 的 RefreshOnly 宽限：状态已到期但到期时刻距今不超过 1900 ms 时仍算"续得上"。
    private bool OwnsStatusWithGrace(uint statusId, long atMs)
    {
        if (!_statuses.TryGetValue(statusId, out var runtime))
            return false;
        if (runtime.ExpiresAtMs < 0 || runtime.ExpiresAtMs >= atMs)
            return true;
        return atMs - runtime.ExpiresAtMs <= RefreshOnlyGraceMs;
    }

    // 期末还挂着的 DoT 还能跳多少：与世界的 `RemainingDotExpectedDamage` 同一份算式，
    // 这条重载数到战斗结束（保真对账用）；`atMs` 不参与计算，只为保持调用点的形状。
    private double DotStockAt(long atMs) => DotStock(_profile.FightEndMs);

    private double DotStock(long horizonCapMs)
    {
        var total = 0d;
        foreach (var pair in _statuses)
        {
            var runtime = pair.Value;
            if (!runtime.IsDot)
                continue;

            var tick = runtime.NextTickAtMs > 0 ? runtime.NextTickAtMs : NextDotTickAt(_cursorAtMs);
            var horizon = Math.Min(horizonCapMs, runtime.ExpiresAtMs >= 0 ? runtime.ExpiresAtMs : long.MaxValue);
            while (tick <= horizon)
            {
                total += Expected(runtime.Potency, runtime.Multiplier, runtime.Rates, true);
                var extra = ExtraDotHosts?.Invoke(runtime.StatusId, tick);
                if (extra is not null)
                {
                    for (var index = 0; index < extra.Count; index++)
                    {
                        var snapshot = extra[index];
                        total += Expected(runtime.Potency, snapshot.Multiplier, new Rates(snapshot.CriticalHitRate, _profile.CriticalHitMultiplier, snapshot.DirectHitRate, _profile.DirectHitMultiplier), true);
                    }
                }

                tick += _profile.DotTickIntervalMs;
            }
        }

        return total;
    }

    // 这一跳要结算的主机行数：主目标一份由模型自己记，额外宿主由观测时间轴按存活期补（没接钩子时用口径常数）。
    private int HostCount(uint statusId, long atMs)
    {
        if (ExtraDotHosts is not { } extra)
            return Math.Max(1, _profile.DotHosts);
        return Math.Max(1, 1 + extra(statusId, atMs).Count);
    }

    // DoT 的一跳：快照里带回当时锁下的倍率与发动率。
    //
    // 同一条 DoT 挂在 N 个敌对目标上时，每个目标各自结算一跳，所以这里按宿主数记 N 行、累加 N 次。
    private void RecordTick(in StatusRuntime runtime, long atMs)
    {
        var potency = runtime.Potency * _profile.DotSpeedMultiplier;
        Record(new PriorityModelLedgerEntry(
            atMs,
            runtime.StatusId,
            true,
            potency,
            runtime.Multiplier,
            runtime.CriticalHitRate,
            runtime.DirectHitRate,
            Expected(runtime.Potency, runtime.Multiplier, runtime.Rates, true)));

        // 额外宿主：各自一份快照（世界按宿主分别锁倍率与发动率）。
        var extra = ExtraDotHosts?.Invoke(runtime.StatusId, atMs);
        if (extra is null)
        {
            for (var host = 1; host < Math.Max(1, _profile.DotHosts); host++)
            {
                Record(new PriorityModelLedgerEntry(
                    atMs,
                    runtime.StatusId,
                    true,
                    potency,
                    runtime.Multiplier,
                    runtime.CriticalHitRate,
                    runtime.DirectHitRate,
                    Expected(runtime.Potency, runtime.Multiplier, runtime.Rates, true)));
            }

            return;
        }

        for (var index = 0; index < extra.Count; index++)
        {
            var snapshot = extra[index];
            var rates = new Rates(snapshot.CriticalHitRate, _profile.CriticalHitMultiplier, snapshot.DirectHitRate, _profile.DirectHitMultiplier);
            Record(new PriorityModelLedgerEntry(
                atMs,
                runtime.StatusId,
                true,
                potency,
                snapshot.Multiplier,
                snapshot.CriticalHitRate,
                snapshot.DirectHitRate,
                Expected(runtime.Potency, snapshot.Multiplier, rates, true)));
        }
    }

    private void Record(in PriorityModelLedgerEntry entry)
    {
        _ledger.Add(entry);
        _total += entry.Expected;
    }

    // 尾声入槽：同一种尾声不重复给，槽满就不再给（世界 `WithCoda` 同一判据）。
    private void AddCoda(BardCoda coda)
    {
        if (coda == BardCoda.None)
            return;
        if (_coda1 == coda || _coda2 == coda || _coda3 == coda)
            return;
        if (_coda1 == BardCoda.None)
        {
            _coda1 = coda;
            return;
        }

        if (_coda2 == BardCoda.None)
        {
            _coda2 = coda;
            return;
        }

        if (_coda3 == BardCoda.None)
            _coda3 = coda;
    }

    private static BardCoda CodaFor(BardSong song) => song switch
    {
        BardSong.MagesBallad => BardCoda.Mage,
        BardSong.ArmysPaeon => BardCoda.Army,
        BardSong.WanderersMinuet => BardCoda.Wanderer,
        _ => BardCoda.None
    };

    // 诗心上限按当前战歌分（放浪神 3、军神 4、贤者 4）；数值归职业包。
    private static int MaxRepertoireFor(BardSong song) => BardGaugeFacts.MaxRepertoireFor(song);

    // Iron Jaws 续期判定的读数容差（离线优先级模型专用，不是模拟世界的状态落地常量）：
    // 本模型读的是外部 parse 的决策时间轴，cast 与状态落地之间本就有服务器固定延迟 + 网络延迟，
    // 所以「cast 那一刻 DoT 名义上刚到期」仍按续上处理。世界侧已改用 StatusLand 因果落地，
    // 那是模拟侧的保真机制；这里保留对外部时间轴的读数口径，两者各自独立、互不引用。
    private const long RefreshOnlyGraceMs = 1_900;

    // 一条挂着的状态：DoT 带施加时刻的快照与下一条跳，buff 只带到期与层数。
    private struct StatusRuntime
    {
        public long ExpiresAtMs;
        public int Stacks;
        public bool IsDot;
        public double Potency;
        public double Multiplier;
        public double CriticalHitRate;
        public double CriticalHitMultiplier;
        public double DirectHitRate;
        public double DirectHitMultiplier;
        public long NextTickAtMs;

        // 状态 id 由字典的键给，记账时要用；只在 DoT 路径读到。
        public uint StatusId;

        public readonly Rates Rates => new(
            CriticalHitRate, CriticalHitMultiplier, DirectHitRate, DirectHitMultiplier);
    }

    // 一组发动率/倍率：直伤每发重算，DoT 用施加那一刻的快照。
    private readonly record struct Rates(
        double CriticalHitRate,
        double CriticalHitMultiplier,
        double DirectHitRate,
        double DirectHitMultiplier);

    // 动作落下之前的量谱读数（威力/段数取档与条件判定都用它）。
    private readonly record struct GaugeSnapshot(
        int SoulVoice,
        int Repertoire,
        BardSong ActiveSong,
        int CodaCount,
        int SongRemainingMs)
    {
        public int ValueOf(SimulatedGaugeFieldId field) => field switch
        {
            SimulatedGaugeFieldId.ActiveSong => (int)ActiveSong,
            SimulatedGaugeFieldId.SoulVoice => SoulVoice,
            SimulatedGaugeFieldId.Repertoire => Repertoire,
            SimulatedGaugeFieldId.CodaCount => CodaCount,
            SimulatedGaugeFieldId.SongRemainingMs => SongRemainingMs,
            _ => 0
        };
    }
}
