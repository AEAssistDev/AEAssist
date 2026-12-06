using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 场景 setup：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // ── 帧外标量 ────────────────────────────────────────────────────
    //
    // 这三个是执行门控读数（热键门控 / 执行门），帧外也要能判。它们与帧里的分区同源：
    // "在战斗中"只有遭遇快照一个出处，"玩家死了"只有玩家记录一个出处——这样就不会出现
    // "帧里说在战斗中、帧外读数说不在"这种同一批事实两个答案的情形。

    public bool IsInCombat => _encounter.InCombat == true;
    public bool IsBetweenAreas => _encounter.IsBetweenAreas == true;
    public bool IsPlayerDead => _player.IsDead;

    /// <summary>当前读条的动作 id；0 = 没在读条。`IMemApiAction.CurrentCastingActionId`、帧的玩家分区
    /// 与对象层读的都是这一个字段——读条只有一处记账，别的都是它的视图。</summary>
    public uint CastingActionId => _castingActionId;

    /// <summary>读条剩余毫秒；没在读条时为 null（"没有读条"与"读条剩余 0"是两件事）。</summary>
    public long? CastRemainingMs => _castingActionId == 0 ? null : _castRemainingMs;

    /// <summary>世界里的本地玩家。`IMemApiClient` 的名字/等级/职业/EntityId 都从这一份读。</summary>
    public SimulatedPlayer Player => _player;

    /// <summary>世界的当前玩家等级。等级只有 `SimulatedPlayer` 一处记账，这里不是第二份。</summary>
    public byte PlayerLevel => _player.Level;

    /// <summary>等级同步影响动作资格和替换，不改玩家本来的等级。</summary>
    public byte EffectivePlayerLevel => _encounter.IsLevelSynced == true && _encounter.SyncedLevel is { } synced
        ? synced : PlayerLevel;

    /// <summary>世界里的当前遭遇。`IMemApiDuty` 的副本状态读数与帧里的遭遇分区同源。</summary>
    public EncounterSnapshot Encounter => _encounter;

    /// <summary>当前区域 id。帧头与 `IMemApiDuty.GetCurrentTerritoryId` 同源。</summary>
    public uint TerritoryId => _territoryId;

    /// <summary>登录态。`IClientState.IsLoggedIn` 由它供给，真实 `MemApiClient` 据此决定报不报本地玩家。</summary>
    public bool IsLoggedIn { get; private set; } = true;

    public void SetLoggedIn(bool loggedIn) => IsLoggedIn = loggedIn;

    /// <summary>当前选中的目标 object id；null 表示没有目标。</summary>
    public bool HasCurrentTarget => _currentTarget.ObjectId is not null;

    public ulong? CurrentTargetObjectId => _currentTarget.ObjectId;

    /// <summary>世界当前的实体表。按 Dalamud 形状问世界的替身（对象表、目标表）从它派生。</summary>
    public ReadOnlySpan<SimEntity> Entities => _entities.AsSpan(0, _entityCount);

    /// <summary>世界当前的队伍表。`IPartyList` 的替身与对象层读它。</summary>
    public ReadOnlySpan<PartyMemberSnapshot> Party => _party.AsSpan(0, _partyCount);

    /// <summary>来源是否整体不可用（`SourceLoss` 场景）。对象层据此报"世界没有这个对象"。</summary>
    public bool IsSourceLost => _sourceLost;

    public bool TryGetEntity(ulong objectId, out SimEntity entity)
    {
        for (var index = 0; index < _entityCount; index++)
        {
            if (_entities[index].Snapshot.ObjectId == objectId)
            {
                entity = _entities[index];
                return true;
            }
        }

        entity = default;
        return false;
    }


    // ── setup（场景只做赋值，战斗规则不在这一层）──────────────────────

    /// <summary>把世界恢复成默认初值（诗人玩家、一场进行中的战斗、诗人量谱），并清掉上一个场景的声明。</summary>
    public void Reset()
    {
        _sourceLost = false;
        _player = SimulatedPlayer.Default;
        // 时间口径跟着玩家职业走：在此之前 `_player` 已经是默认玩家，所以这一行读到的是诗人包的那份
        // （没装包时是中立默认）。下面的 `_gcdDurationMs`/`_nextExclusiveRecastGroup` 都读 `_timing`。
        ResolveJobTiming();
        _currentTarget = new CurrentTargetSnapshot(DefaultTargetObjectId);
        ResetGaugeModel(CreateDefaultGaugeModel());
        _encounter = DefaultEncounter;
        _territoryId = 1;
        _runtimeSessionId = 1;
        IsLoggedIn = true;
        FocusTargetObjectId = null;
        MouseOverTargetObjectId = null;
        _entityCount = 0;
        _partyCount = 0;
        _statusCount = 0;
        _observation = default;
        _hasObservation = false;
        // 动作规格与替换边要清：不清的话"同一 setup → 同一起点"在表这一层就不成立。清完不靠场景补，
        // 环境在 `Select` → `ApplyScenarioToWorld` 里把同一份技能表重新铺进来，跑哪个场景铺的都是它。
        _specCount = 0;
        _replacementCount = 0;
        // 使用账跟着技能表一起清（它按表的存储下标记账）：上一场的提交不该算进这一场的"用过哪些"。
        Array.Clear(_usedActionCounts);
        // 出手日志同理：它是"这一场"的诊断账，上一场的出手不能带进来。
        _useLog.Clear();
        // 武器技能序号也是"这一场"的账：同一个 setup 必须从第 1 发起数。
        _weaponUseCount = 0;
        // 运气脚本是这一场的声明：上一场的脚本不该跟着进这一场（缺失 = 内置采样）。
        _procScript = null;
        // 世界线的 seed 也是"这一场"的身份：同一 setup 必须从同一条运气起跑。
        ProcSeed = SimulatedProcSampler.DefaultSeed;
        // 复唱（动作与道具）、动画锁、咏唱也都清掉，于是同一个 setup 一定给出同一个起点，
        // 与"同一 setup + 同一推进序列 → 逐帧一致"这条要求对得上。动作复唱组若保留，
        // 就会变成"同一个 Select 两次跑出不同结果"；确定性的起点更重要。
        //
        _recastCount = 0;
        _itemRecastCount = 0;
        // 窄口子的两组原始事实确实是场景自己声明的（`DeclareOmnidirectional`/`DeclareActionUsable`），跟着一起清。
        _omnidirectionalCount = 0;
        _actionUsableCount = 0;
        // 敌对列表与视线阻挡同样是场景声明：上一场挡住的目标不该跟着进这一场。
        ResetEnemyList();
        // 累积规则也是声明，与技能表同一待遇：不清的话"同一 setup → 同一起点"在规则这一层不成立。
        _gaugeRuleCount = 0;
        // 伤害修正与伤害账也归零：上一场的增伤/累计伤害不该算进这一场。
        _damageModifierCount = 0;
        _rateModifierCount = 0;
        _potencyScalingCount = 0;
        _linearPotencyScalingCount = 0;
        _hitScalingCount = 0;
        ResetDamage();
        // 状态时间轴是"这一场"的诊断账：清历史、保留开关（`EnableStatusTimeline` 是宿主声明）。
        ClearStatusTimeline();
        // 战斗时钟与支援窗口的诊断账也归零：下一场要从"开打那一刻"重新数相位，
        // 否则同一份 setup 会因为上一场打了两分钟而从一个不同的窗口相位起跑（`Reset` = 同一起点）。
        CombatElapsedMs = 0;
        PotencyInSupportWindow = 0;
        // 目标 DoT 的全局 3 秒节拍也归零：同一 setup 的第一次跳必须落在同一时刻。
        _dotTickPhaseMs = 0;
        // 队伍抽象也是这一场的声明：上一场的队友不该跟着进这一场。
        ResetParty();
        // 时间轴是这一场的数据：换场景就回到"全程可打"，累计的被迫空转/免疫时长也跟着归零。
        _schedule = FightSchedule.Free;
        _window = FightWindow.None;
        _forcedIdleMs = 0;
        _invulnerableMs = 0;
        _untargetableMs = 0;
        // 目标表与 DoT 黑名单也是这一场的声明：实体/状态表已经清空，这两张投影不能留着上一场的。
        _timelineTargetCount = 0;
        _dotBlacklistCount = 0;
        // 复活边与恢复窗的两本账跟着时间轴一起清：上一场的复活不该算进这一场的恢复读数。
        LastResurrectionAtMs = 0;
        ResurrectionCount = 0;
        PostResurrectionPotency = 0;
        PostResurrectionGcds = 0;
        // 这两个也是声明，跟着一起回到默认值（场景要改就在 Reset 之后的 setup 里改）。
        _gcdDurationMs = (long)_timing.GcdRecastMs;
        _gcdDurationOverrideMs = null;
        _skillSpeed = null;
        _spellSpeed = null;
        _spellSpeedMultiplier = 1f;
        _dotSpeedMultiplier = 1.0;
        _potionItemId = 0;
        _nextExclusiveRecastGroup = (ushort)(_timing.GcdRecastGroup + 1);
        _animationLockMs = 0f;
        _castingActionId = 0;
        _castRemainingMs = 0;
        _comboActionId = 0;
        _comboExpiresAtMs = 0;
        // 待投递的动作事件也要清：它是上一场战斗留下的，不清的话下一场的第一帧会把它当成
        // 刚发生的动作报出去（`CopyEvents` 是唯一生产点、`OnPublished` 是唯一清除点，
        // 中间隔一次 `Reset` 时没人清）。这一条属于"同一个 setup 必须给出同一个起点"。
        _pendingAction = null;
        // 队列也是上一场留下的：不清的话下一场第一次推进就会把上一场排到一半的一发放出去。
        ClearQueue();
        // 事件队列与计数同样是"这一场"的：清完 `EmittedEvents == ConsumedEvents == PendingEvents == 0`，
        // 不变量从同一个起点重新成立。
        ClearEvents();
        // 动作序号故意不清：它是个只增不减的计数器，唯一的用途是"相对上一次读取有没有推进"，
        // 保留它不影响任何判断（真实环境里换个场景也不会让游戏那个序号回到 0）。
        // 它也是帧侧事件分区的唯一来源，清掉会让下一次 `ReadActionSequence` 把一个历史动作
        // 报成"刚刚用掉了一个"。
    }

    /// <summary>换玩家（职业、等级、属性一起换）。时间口径与量谱都跟着职业走，两者都要重取。</summary>
    public void SetPlayer(SimulatedPlayer player)
    {
        _comboActionId = 0;
        _comboExpiresAtMs = 0;
        _player = player;
        ResolveJobTiming();
        // 量谱模型也必须同批换掉：`_gaugeModel` 是"当前量谱归谁"的唯一答案，只换时间口径会留下
        // "机工玩家 + 诗人量谱"的世界——`CurrentGauge` 报 `Kind=Bard`，无包职业还被旧模型回答字段。
        // 换成新职业的初始量谱（没注册包就是空模型，字段读不到），与 `Reset` 用同一个默认。
        ResetGaugeModel(CreateDefaultGaugeModel());
    }

    /// <summary>设置玩家等级。等级是世界的既有字段（`SimulatedPlayer.Level`），不新增平行的等级字段——
    /// 否则帧、`IMemApiClient` 与 `IsUnlocked` 会各读一份，那正是这个环境要避免的"同一批事实两个答案"。</summary>
    public void SetPlayerLevel(byte level) => _player = _player with { Level = level };

    public void SetSourceLoss(bool lost) => _sourceLost = lost;

    public void SetHeader(uint territoryId, ulong runtimeSessionId)
    {
        _territoryId = territoryId;
        _runtimeSessionId = runtimeSessionId;
    }

    public void SetCurrentTarget(ulong? objectId) => _currentTarget = new CurrentTargetSnapshot(objectId);

    /// <summary>焦点目标的 object id；null 表示没有。`ITargetManager.FocusTarget` 读它。</summary>
    public ulong? FocusTargetObjectId { get; private set; }

    /// <summary>鼠标指向目标的 object id；null 表示没有。`ITargetManager.MouseOverTarget` 读它。</summary>
    public ulong? MouseOverTargetObjectId { get; private set; }

    public void SetFocusTarget(ulong? objectId) => FocusTargetObjectId = objectId;

    public void SetMouseOverTarget(ulong? objectId) => MouseOverTargetObjectId = objectId;

    // ── 目标侧的原始事实声明（窄口子的模拟侧）──────────────────────────
    //
    // 这两组事等价于真机上的 BNpcBase 表列与 `ActionManager.CanUseActionOnTarget`——只有环境知道，
    // 世界没有从别处推出来的办法。所以它们是场景铺进来的输入：铺了什么，口子就答什么；
    // 没声明过就报"读不到"（`TryRead*` 返回 false），由口子的模拟侧转成明确的失败，
    // 而不是猜一个值——猜出来的 `true` 会让"这个技能打不到那个目标"的分支永远走不到。

    /// <summary>声明"这个 BaseId 是不是全方位"（真机上是 BNpcBase 表的 IsOmnidirectional 列）。</summary>
    public void DeclareOmnidirectional(uint baseId, bool omnidirectional)
    {
        var index = IndexOfKey<OmnidirectionalFact, uint, OmnidirectionalBaseIdSelector>(_omnidirectional, _omnidirectionalCount, baseId);
        if (index >= 0)
        {
            _omnidirectional[index] = new OmnidirectionalFact(baseId, omnidirectional);
            return;
        }

        ThrowIfFull(_omnidirectionalCount, _omnidirectional.Length, "全方向声明");
        _omnidirectional[_omnidirectionalCount++] = new OmnidirectionalFact(baseId, omnidirectional);
    }

    public bool TryReadOmnidirectional(uint baseId, out bool omnidirectional)
    {
        if (TryGetByKey<OmnidirectionalFact, uint, OmnidirectionalBaseIdSelector>(_omnidirectional, _omnidirectionalCount, baseId, out var fact))
        {
            omnidirectional = fact.Omnidirectional;
            return true;
        }

        omnidirectional = false;
        return false;
    }

    /// <summary>声明"能不能对这个目标用这个动作"（真机上是 `ActionManager.CanUseActionOnTarget`）。</summary>
    public void DeclareActionUsableOnTarget(ulong targetObjectId, uint actionId, bool usable)
    {
        var index = IndexOfKey<ActionUsableFact, (ulong TargetObjectId, uint ActionId), ActionUsableKeySelector>(_actionUsable, _actionUsableCount, (targetObjectId, actionId));
        if (index >= 0)
        {
            _actionUsable[index] = new ActionUsableFact(targetObjectId, actionId, usable);
            return;
        }

        ThrowIfFull(_actionUsableCount, _actionUsable.Length, "可用性声明");
        _actionUsable[_actionUsableCount++] = new ActionUsableFact(targetObjectId, actionId, usable);
    }

    public bool TryReadActionUsableOnTarget(ulong targetObjectId, uint actionId, out bool usable)
    {
        if (TryGetByKey<ActionUsableFact, (ulong TargetObjectId, uint ActionId), ActionUsableKeySelector>(_actionUsable, _actionUsableCount, (targetObjectId, actionId), out var fact))
        {
            usable = fact.Usable;
            return true;
        }

        usable = false;
        return false;
    }

    // 值类型键提取器：供定长表泛型特化内联。
    private readonly struct OmnidirectionalBaseIdSelector : IKeySelector<OmnidirectionalFact, uint>
    {
        public uint Select(in OmnidirectionalFact item) => item.BaseId;
    }

    private readonly struct ActionUsableKeySelector : IKeySelector<ActionUsableFact, (ulong TargetObjectId, uint ActionId)>
    {
        public (ulong TargetObjectId, uint ActionId) Select(in ActionUsableFact item) => (item.TargetObjectId, item.ActionId);
    }

    public void SetEncounter(EncounterSnapshot encounter)
    {
        _encounter = encounter;
        if (_gaugeModel is { TimersRequireCombat: true })
            RefreshGaugeEvents();
    }

    /// <summary>声明"用户选中了哪个目标"。观测时刻不在这里给——它是读的时候从虚拟时钟取的，
    /// 否则一次 setup 之后时间往前走，这个时刻就永远停在过去。</summary>
    public void SetUserTargetObservation(TargetObservationOrigin origin, ulong objectId, CombatEntityCategory? category)
    {
        _observation = new UserTargetObservation(origin, objectId, category, 0);
        _hasObservation = true;
    }

    public void SetEntities(ReadOnlySpan<SimEntity> entities) =>
        _entityCount = CopyInto(entities, _entities, nameof(entities), "实体表");

    public void SetParty(ReadOnlySpan<PartyMemberSnapshot> party) =>
        _partyCount = CopyInto(party, _party, nameof(party), "队伍表");

    public void SetStatuses(ReadOnlySpan<StatusSnapshot> statuses)
    {
        _statusCount = CopyInto(statuses, _statuses, nameof(statuses), "状态表");
        // 铺进来的状态同样要进事件账：给它一个实例号与绝对到期时刻，并排到期边。
        // 剩余时长读不到（null）表示"不知道什么时候到期"，不排到期。
        var now = _clock.ElapsedMs;
        for (var index = 0; index < _statusCount; index++)
        {
            var remaining = _statuses[index].RemainingMs;
            var expiresAtMs = remaining is { } value ? now + value : -1;
            _statusRuntimes[index] = StatusRuntime.None with
            {
                ExpiresAtMs = expiresAtMs,
                InstanceId = ++_nextStatusInstance
            };
            ScheduleStatusEvents(index);
        }
    }

    // ── 运气脚本（setup 阶段）────────────────────────────────────────
    //
    // 鹰眼 / 诗心这类概率事件改为显式输入：重放与训练需要
    // 同一份脚本 → 同一套运气，不同权重才在同一条起跑线上比。脚本是声明，不是历史——
    // 它不描述"已经发生了几次"，只描述"第几发/第几次判定该给"。

    /// <summary>
    /// 这条世界线的随机 seed：所有没被脚本接管的随机判定都由它决定（今天只有鹰眼，
    /// 诗心的采样走量谱模型自己的键、同样读这个 seed）。
    ///
    /// <para>
    /// <b>为什么 seed 归世界而不归量谱模型。</b>模型会在 `Reset` / `SetGauge` / 死亡时被换掉；
    /// seed 存在模型里就等于"换个模型换一条运气"，而"同一个 setup 一定给出同一个起点"是本工程的
    /// 硬约定。世界是那个不会中途被换的对象，所以它才是持有者。
    /// </para>
    /// <para>
    /// <b>它只是世界线的身份，不是策略的输入。</b>planner 拿不到它（内核构造器没有 seed 参数，
    /// 有反射门钉住），拿到的只有概率分布。
    /// </para>
    /// </summary>
    public ulong ProcSeed { get; private set; } = SimulatedProcSampler.DefaultSeed;

    /// <summary>
    /// 换一条世界线（setup 阶段）。同一个 seed 永远重放出同一条运气，换 seed 就是另一条——
    /// 这是"改世界未来 seed 不改当前首动作"那条门的操作面。
    /// </summary>
    public void DeclareProcSeed(ulong seed) => ProcSeed = seed;

    /// <summary>
    /// 声明这一场的运气脚本（鹰眼 / 诗心）。只在 setup 阶段声明；`null` = 不声明。
    ///
    /// 兼容性保证：没声明（或声明的脚本在某个接缝上是空的）时，那个接缝走内置的
    /// 概率采样（`SimulatedProcSampler`，seed 取自 <see cref="ProcSeed"/>），
    /// 而不是 4/5 的确定性节拍。
    /// 两个接缝各自独立：只脚本化诗心不会关掉鹰眼的采样。
    /// 声明之后世界不再自己决定这些 proc——脚本是唯一来源，不会与概率采样双触发。
    /// </summary>
    public void DeclareProcScript(SimulatedProcScript? script) => _procScript = script;

    /// <summary>这一场声明的运气脚本；null = 没声明（两个接缝都按内置采样）。报告与训练器读它。</summary>
    public SimulatedProcScript? ProcScript => _procScript;

    // ── 量谱累积规则声明（setup 阶段）──────────────────────────────────
    //
    // "歌生效时每打一个武器技能攒灵魂之声/诗心"是规则不是技能属性，所以它在技能表之外单独声明。
    // 与 `DeclareRange` 同一时机、同一条理由：只在 setup 阶段声明，运行中改声明是可复现性的敌人。

    /// <summary>声明一条量谱累积规则（条件 + 触发类别 + 效果）。逐条追加，容量满了当场抛。</summary>
    public void DeclareGaugeRules(params SimulatedGaugeRule[] rules)
    {
        foreach (var rule in rules)
        {
            ThrowIfFull(_gaugeRuleCount, _gaugeRules.Length, "量谱累积规则");
            _gaugeRules[_gaugeRuleCount++] = rule;
        }
    }

    /// <summary>声明伤害修正（增伤/易伤）。只有 DoT 快照与直伤记账读它；容量满了当场抛。</summary>
    public void DeclareDamageModifiers(params SimulatedDamageModifier[] modifiers)
    {
        foreach (var modifier in modifiers)
        {
            ThrowIfFull(_damageModifierCount, _damageModifiers.Length, "伤害修正");
            _damageModifiers[_damageModifierCount++] = modifier;
        }
    }

    /// <summary>声明发动率增益（战歌的暴击/直击率、战斗之声的直击率）。只在伤害判定里生效。</summary>
    public void DeclareRateModifiers(params SimulatedRateModifier[] modifiers)
    {
        foreach (var modifier in modifiers)
        {
            ThrowIfFull(_rateModifierCount, _rateModifiers.Length, "发动率增益");
            _rateModifiers[_rateModifierCount++] = modifier;
        }
    }

    /// <summary>
    /// 设置面板属性（暴击/直击/信念），并据此折算基准发动率与倍率。这是主入口；模拟器从命令行
    /// 收真机读数，测试也可以直接用它（例如暴击 3200 → 25% 发动率 / 1.6 倍率）。
    /// </summary>
    public void SetCombatStats(SimulatedCombatStats stats)
    {
        _combatStats = stats;
        _hitRates = stats.ToHitRates();
        _determinationMultiplier = stats.DeterminationMultiplier;
    }

    /// <summary>
    /// 直接指定基准发动率/倍率（测试与特殊场景用）。它绕过面板公式，用于"就要 50% 暴击"这类
    /// 断言；生产路径（场景/命令行）走 <see cref="SetCombatStats"/>。信念倍率在这里固定为 1。
    /// </summary>
    public void SetHitRates(SimulatedHitRates rates)
    {
        _hitRates = rates;
        _determinationMultiplier = 1.0;
    }

    /// <summary>当前面板属性（驱动器与面板读它）。</summary>
    public SimulatedCombatStats CombatStats => _combatStats;

    /// <summary>声明分段威力表（Apex 按灵魂之声、Pitch Perfect 按诗心等）。容量满了当场抛。</summary>
    public void DeclarePotencyScalings(params SimulatedPotencyScaling[] scalings)
    {
        foreach (var scaling in scalings)
        {
            ThrowIfFull(_potencyScalingCount, _potencyScalings.Length, "分段威力");
            _potencyScalings[_potencyScalingCount++] = scaling;
        }
    }

    /// <summary>声明线性分段威力表（绝峰箭按灵魂之声每点 +7）。容量满了当场抛。</summary>
    public void DeclareLinearPotencyScalings(params SimulatedLinearPotencyScaling[] scalings)
    {
        foreach (var scaling in scalings)
        {
            ThrowIfFull(_linearPotencyScalingCount, _linearPotencyScalings.Length, "线性分段威力");
            _linearPotencyScalings[_linearPotencyScalingCount++] = scaling;
        }
    }

    /// <summary>声明分段段数表（纷乱箭让下一发单体武器技能打 3 段）。容量满了当场抛。</summary>
    public void DeclareHitScalings(params SimulatedHitScaling[] scalings)
    {
        foreach (var scaling in scalings)
        {
            ThrowIfFull(_hitScalingCount, _hitScalings.Length, "分段段数");
            _hitScalings[_hitScalingCount++] = scaling;
        }
    }

    /// <summary>声明 GCD 基准时长：GCD 复唱组还没有过条目时，`GetGCDDurationMs` 报它。</summary>
    public void SetGcdDurationMs(long durationMs)
    {
        _gcdDurationMs = Math.Max(1, durationMs);
        _gcdDurationOverrideMs = _gcdDurationMs;
    }

    /// <summary>
    /// 按满级技能速度改写 GCD 复唱的基准（见 `SimulatedActionTiming.GcdMsForSkillSpeed`），
    /// 同时改写 DoT 的速度强度（`SimulatedCombatStats.DotSpeedMultiplier`：1162 → 1.034）。
    /// 必须在 `Declare` 之前调用：已经进表的规格不会回头改；null = 恢复 2500ms 基准与 1.0 的 DoT 强度。
    /// 只作用于仍使用 `GcdRecastMs` 的 GCD，显式声明了别的复唱值的动作保持原样。
    /// </summary>
    public void SetSkillSpeed(uint? skillSpeed)
    {
        _skillSpeed = skillSpeed;
        // 第一发 GCD 还没有复唱组条目时，`GetGCDDurationMs` 读 `_gcdDurationMs`；不一起改，
        // 开场的读数会停留在 2500 而之后的读数变成 2415——同一个量两个答案。
        _gcdDurationMs = skillSpeed is { } value
            ? (long)SimulatedActionTiming.GcdMsForSkillSpeed(value)
            : (long)_timing.GcdRecastMs;
        // 速度对 DoT 的强度是另一条（镜像）公式：1162 → 1.034。直伤不吃它。
        _dotSpeedMultiplier = skillSpeed is { } dotSpeed
            ? SimulatedCombatStats.DotSpeedMultiplier(dotSpeed)
            : 1.0;
    }
    /// <summary>按满级咏唱速度改写读条时长倍率；null = 恢复无修正（1.0）。</summary>
    public void SetSpellSpeed(uint? spellSpeed)
    {
        _spellSpeed = spellSpeed;
        _spellSpeedMultiplier = spellSpeed is { } value
            ? SimulatedActionTiming.SpeedScaledMs(1_000f, value) / 1_000f
            : 1f;
    }

    /// <summary>声明"宿主按用户配置解析出的爆发药物品 id"；0 = 用户没配（于是药水条目报不可用）。</summary>
    public void SetPotionItemId(uint itemId) => _potionItemId = itemId;

    // ── 铺中间态（setup 阶段）────────────────────────────────────────
    //
    // 没有这一面，场景只能从"开场那一秒"推演，于是所有以"爆发刚打完 / 打了一会儿之后"为前提的规则
    // 在模拟环境里根本摆不出来。铺的是既有的那份状态（动作走复唱组那张表、道具走 `_itemRecasts`），
    // 没有第二套"在冷却中"的表示——`Advance` 推的就是它，读就绪读的也是它。

    /// <summary>
    /// setup：把一个已声明的动作铺成"复唱中，已过去 <paramref name="elapsedMs"/> 毫秒"。
    ///
    /// 已过去量必须能指定——"爆发刚打完"与"打完 20 秒之后"在"哪些技能就绪"上是相反的答案，
    /// 区分它们全靠这个数。超出复唱总时长的量钳到总时长而不是抛：铺成"早就转好了"是场景一句
    /// 正当的话（`PutOnRecast(101, 999_999)` 就是"这条技能现在就绪"）；负数钳到 0 = 刚打出去。
    /// 多充能技能照旧充能那条语义（已过去量够扣几层就有几层），因为写的正是同一份 Elapsed。
    ///
    /// 铺的是状态，不是历史：世界不会因此声称这个动作被提交过——`ActionRequests`、动作序号、
    /// `LastActionId` 与待投递的动作事件都不动。于是基于历史的读数（ACR 侧的
    /// `FrameQuery.RecentlyUsedAction`）在铺出来的环境里读不到那一段，这是可预期的差异，
    /// 记在 `AGENTS.md` 里。
    ///
    /// 只在 setup 阶段用（与 `DeclareRange` 同一条理由：运行中改状态不是正规路径）。
    /// 未声明的 id、以及声明成道具/药水的 id 一律当场抛——铺进一个没有任何读法会去读的地方
    /// 就是静默的错答案，正是本仓库反复在防的那一类。
    /// </summary>
    public void PutOnRecast(uint actionId, long elapsedMs)
    {
        if (!TryFindSpec(actionId, out var spec))
            throw new InvalidOperationException($"动作 {actionId} 不在技能表里，铺不了复唱");
        // 类别写反会把同一个问题拆成两个答案：动作的复唱读数（`IsReady`/`GetCooldownMs`/`CurrentCharges`）
        // 与帧上的动作条目都走 `RecastOf → _recasts`，而道具的帧条目（`ReadItemEntry` → `ReadItemState`）
        // 读的是 `_itemRecasts`。所以拿 `PutOnRecast` 铺一个道具，`IsReady(itemId)` 会说"在复唱"，
        // 帧上的道具条目会说"没在复唱"——两个答案。真要做的是 `PutItemOnRecast`。
        if (spec.Kind is SimulatedActionKind.Item or SimulatedActionKind.Potion)
            throw new InvalidOperationException($"道具/药水 {actionId} 不是动作，铺复唱要走 PutItemOnRecast");

        var index = EnsureRecastSlot(RecastGroupOf(spec), PerChargeOf(spec), spec.Charges);
        var state = _recasts[index];
        _recasts[index] = state with { ElapsedMs = Math.Clamp(elapsedMs, 0, state.TotalMs) };
        ScheduleRecastEvents(state.Group);
    }

    /// <summary>
    /// setup：把一个已声明的道具铺成"复唱中，已过去 <paramref name="elapsedMs"/> 毫秒"。
    /// 语义与 <see cref="PutOnRecast"/> 逐条一样：已过去量可指定、钳位在两端、铺状态不铺历史、
    /// 只在 setup 阶段用、未声明的 id 当场抛。
    ///
    /// 两处不同都出自道具复唱本来的形状：道具不是资源条而是一条从 0 涨到总时长的普通倒计时，
    /// 它的"转好了"表现为不留记录（`AdvanceItemRecasts` 也是涨满就删）。所以钳到总时长
    ///（含超长值）时报的是"没在复唱"，而不是留一条"剩余 0"的记录——留着的话 `RecastActive`
    /// 与"剩余 0"这两个读数会互相打架。
    /// </summary>
    public void PutItemOnRecast(uint itemId, long elapsedMs)
    {
        if (!TryFindSpec(itemId, out var spec))
            throw new InvalidOperationException($"道具 {itemId} 不在技能表里，铺不了复唱");
        // 反过来：动作的复唱读数全走 `RecastOf → _recasts`，而 `_itemRecasts` 只有声明成道具的 id
        // 才有人读（`ReadItemState` 先筛类别，非道具直接报"没有"）。所以把一个动作铺进 `_itemRecasts`
        // 是没有任何读法会去读的静默错答案。
        if (spec.Kind is not (SimulatedActionKind.Item or SimulatedActionKind.Potion))
            throw new InvalidOperationException($"动作 {itemId} 不是道具/药水，铺复唱要走 PutOnRecast");

        var total = PerChargeOf(spec);
        var elapsed = Math.Clamp(elapsedMs, 0, total);
        var index = FindItemRecast(itemId);

        // 铺成"早就转好了" = 不留记录，与 `AdvanceItemRecasts` 同一条不变式。
        // 压缩走 `RemoveAtAndCompact` 那一份实现：手抄两份迟早会不一样。
        if (elapsed >= total)
        {
            if (index >= 0)
                _itemRecastCount = RemoveAtAndCompact(_itemRecasts, _itemRecastCount, index);
            return;
        }

        if (index >= 0)
        {
            _itemRecasts[index] = new ItemRecastState(itemId, total, elapsed);
            return;
        }

        ThrowIfFull(_itemRecastCount, ItemRecastCapacity, "道具复唱表");
        _itemRecasts[_itemRecastCount++] = new ItemRecastState(itemId, total, elapsed);
    }

    // ── 血量（按声明变化，世界不做伤害公式）──────────────────────────

    /// <summary>按场景声明的量扣血。返回 false = 这个实体没找到，或者它没声明血量——
    /// 世界不替它编一个（"按声明变化"里的"声明"就是这个意思）。血量归零的实体在帧上变成
    /// 已死亡且不可选中，队伍分区同步。</summary>
    public bool ApplyDamage(ulong objectId, uint amount) => ChangeHp(objectId, -(long)amount);

    /// <summary>按场景声明的量回血。返回 false 的语义同 <see cref="ApplyDamage"/>。</summary>
    public bool ApplyHeal(ulong objectId, uint amount) => ChangeHp(objectId, amount);

    private bool ChangeHp(ulong objectId, long delta)
    {
        var applied = false;

        // 本地玩家、实体表、队伍表里都可能有这个 id（模拟器里玩家既是玩家记录、又是 0 号实体与 1 号队员），
        // 所以三处一起更新——只更新一处就会立刻出现"玩家掉了血、队伍分区还是满的"这种同一件事两个答案。
        if (objectId == _player.ObjectId)
        {
            var hp = ClampHp(_player.CurrentHp + delta, _player.MaxHp);
            _player = _player with { CurrentHp = hp, IsDead = hp == 0 };
            if (hp == 0)
                _comboExpiresAtMs = 0;
            applied = true;
        }

        for (var index = 0; index < _entityCount; index++)
        {
            if (_entities[index].Snapshot.ObjectId != objectId)
                continue;
            var snapshot = _entities[index].Snapshot;
            // 没声明血量的实体不吃伤害——"按声明变化"里的声明就是这个意思，世界不替它编一个。
            if (snapshot.CurrentHp is not { } currentHp || snapshot.MaxHp is not { } maxHp)
                continue;
            var hp = ClampHp(currentHp + delta, maxHp);
            _entities[index] = _entities[index] with
            {
                Snapshot = snapshot with
                {
                    CurrentHp = hp,
                    // 血量归零 → 已死亡且不可选中；回血到 0 以上就按可选中报回去。
                    // 全局不可选中窗仍然压在上面：这里不能把"窗开着"改成"能选中"。
                    IsDead = hp == 0,
                    IsTargetable = hp > 0 && (_window & FightWindow.Untargetable) == 0
                }
            };
            if (hp == 0)
                MarkTimelineTargetDead(objectId);
            applied = true;
        }

        for (var index = 0; index < _partyCount; index++)
        {
            if (_party[index].ObjectId != objectId)
                continue;
            var member = _party[index];
            if (member.CurrentHp is not { } currentHp || member.MaxHp is not { } maxHp)
                continue;
            var hp = ClampHp(currentHp + delta, maxHp);
            _party[index] = member with { CurrentHp = hp, IsDead = hp == 0 };
            applied = true;
        }

        return applied;
    }

    // 无符号血量加减的公共钳位：先按有符号算，再夹回 [0, MaxHp]。
    private static uint ClampHp(long hp, uint maxHp) =>
        hp <= 0 ? 0u : hp >= maxHp ? maxHp : (uint)hp;
}

