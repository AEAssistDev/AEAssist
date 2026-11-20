using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;

namespace AEAssist4.CombatRoutine;

// 战斗帧快照源：从 MemApi 等底层读取分区的原始数据；全部签名使用 Contracts 帧值。
public interface ICombatFrameSnapshotSource
{
    // 宿主单调毫秒时钟。
    long MonotonicTimeMs { get; }
    // 快照 generation；来源整体状态重建时递增（默认恒 0，表示无 generation 跟踪）。
    long SnapshotGeneration => 0;
    CombatFrameHeader ReadHeader(long sampledAtMs);
    PlayerSnapshot? ReadPlayer();
    bool TryReadCurrentTarget(out CurrentTargetSnapshot target) { target = default; return false; }
    bool TryCopyEntities(Span<EntitySnapshot> destination, out int count);
    bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count);
    bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count);
    int CopyEvents(long windowStartMs, long windowEndMs, Span<CombatEvent> destination, out EventLoss loss);
    bool TryReadGauge(out JobGaugePayload gauge) { gauge = default; return false; }
    bool TryReadEncounter(out EncounterSnapshot encounter) { encounter = default; return false; }
    bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count) { count = 0; return false; }
    bool TryReadUserTargetObservation(out UserTargetObservation observation) { observation = default; return false; }

    // 宿主已读回确认的硬目标切换；从硬目标推断手动选择的来源应随之更新观察基线。
    void OnProgrammaticTargetSelected(ulong objectId) { }

    // 敌对列表分区（游戏"敌人列表"）。默认**不支持**：帧上会报 Unavailable，列表相关的规则不生效——
    // 读不到整张表与"表里没有敌人"是两件事，前者不许伪装成后者。
    bool SupportsEnemyList => false;
    bool TryCopyEnemyList(Span<EnemyListEntry> destination, out int count) { count = 0; return false; }

    // 该帧确实发布出去后的回调（跳帧不调用）。
    // 来源可以据此清理"只在被投递后才算送达"的状态：CopyEvents 在决定跳帧之前就会被调用，
    // 如果来源在那时就消费掉事件，一次跳帧就永久丢掉一次确认。
    void OnPublished() { }

    // 从实体表中实时读取单个实体（提交前 live 校验用）；实现可覆盖以走更快的查询路径。
    bool TryReadLiveEntity(ulong objectId, out EntitySnapshot entity)
    {
        Span<EntitySnapshot> entities = stackalloc EntitySnapshot[256];
        if (objectId != 0 && TryCopyEntities(entities, out var count))
            for (var index = 0; index < Math.Min(count, entities.Length); index++)
                if (entities[index].ObjectId == objectId) { entity = entities[index]; return true; }
        entity = default;
        return false;
    }
}

// 战斗帧发布者：两块固定缓冲轮换，把快照源数据组装为不可变 CombatFrame。
// 采样不连贯（玩家缺失/拷贝失败/容量溢出/generation 变了/量谱损坏）时整帧跳过——回调不执行，只累计跳过计数；
// 已发布的帧保证完全可信：集合为空即确实为空，未知事实用可空字段表示。
public sealed class CombatFramePublisher
{
    private readonly ICombatFrameSnapshotSource _source;
    private readonly TargetMemory _memory;
    // 视线拒绝记忆：宿主在提交失败时写，每帧随帧发布；null 表示宿主没有这一路（帧上 BlockedTargets 恒空）。
    private readonly TargetRejectionMemory? _rejections;
    private readonly Buffer[] _buffers;
    private int _next;
    private long _windowEndMs;
    // 采样配置与它的 key→槽位索引作为一个整体发布：分两次读会在读取之间被换掉，索引就跟表对不上了。
    private ActionSamplerPlan _plan = new([], default);
    private long _samplerGeneration;
    // 已经核对过"来源按声明顺序回填"的 generation。换 generation 后的第一帧核对一次，之后不再付这份钱。
    private long _verifiedGeneration;
    private FramePublishDiagnostics _diagnostics;
    // 量谱钳位诊断用的职业包查找。默认走 `JobPackRegistry`；测试可以注入，避免全局注册表在并行测试里互相覆盖。
    private readonly Func<JobGaugeKind, IJobPack?> _gaugePackResolver;

    public CombatFramePublisher(ICombatFrameSnapshotSource source, TargetMemory memory, int entityCapacity = 256, int partyCapacity = 8, int statusCapacity = 512, int eventCapacity = 256, IReadOnlyList<ActionSamplerEntry>? declaredActions = null, int actionStateCapacity = 256, int enemyListCapacity = 64, int blockedTargetCapacity = 16, TargetRejectionMemory? rejections = null, Func<JobGaugeKind, IJobPack?>? gaugePackResolver = null)
    {
        _source = source;
        _memory = memory;
        _rejections = rejections;
        _gaugePackResolver = gaugePackResolver ?? JobPackRegistry.ForGauge;
        _buffers =
        [
            new Buffer(entityCapacity, partyCapacity, statusCapacity, eventCapacity, actionStateCapacity, enemyListCapacity, blockedTargetCapacity),
            new Buffer(entityCapacity, partyCapacity, statusCapacity, eventCapacity, actionStateCapacity, enemyListCapacity, blockedTargetCapacity)
        ];
        if (declaredActions is { } actions)
            ConfigureActions(actions);
        _windowEndMs = source.MonotonicTimeMs;
    }

    // 冻结新的动作采样配置，返回新 generation；按 key 去重并稳定排序（声明顺序无关），容量超限直接拒绝（配置错误，不运行期截断）。
    // 排序后的顺序就是槽位顺序，也就是来源必须照抄的回填顺序——查询索引建立在同一条不变量上。
    public long ConfigureActions(IReadOnlyList<ActionSamplerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > _buffers[0].ActionStates.Length) throw new ArgumentOutOfRangeException(nameof(entries));
        var frozen = entries.DistinctBy(entry => entry.Key).OrderBy(entry => entry.Key.Value, StringComparer.Ordinal).ToArray();
        // 桶表每次新分配，绝不原地重建：LastFrame 会跨帧持有旧帧，原地重建会让旧帧的索引指到新表上。
        var buckets = new int[ActionStateIndex.TableSize(frozen.Length)];
        var index = ActionStateIndex.Build(buckets, frozen.Select(entry => entry.Key.Value).ToArray());
        Volatile.Write(ref _plan, new ActionSamplerPlan(frozen, index));
        return Interlocked.Increment(ref _samplerGeneration);
    }

    // 帧发布诊断（只增不减的累计计数）。
    public FramePublishDiagnostics Diagnostics => _diagnostics;

    /// <summary>采样连贯时组装帧并调用 callback（返回 true）；不连贯整帧跳过（返回 false），事件窗口边界照常推进保持连续。</summary>
    public bool TryPublish(Action<CombatFrame> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        // 两块固定缓冲轮换：当前 callback 完成前不会被下一帧覆盖。
        var buffer = _buffers[_next];
        _next ^= 1;
        var windowStart = _windowEndMs;
        var windowEnd = _source.MonotonicTimeMs;
        var samplerGeneration = Volatile.Read(ref _samplerGeneration);
        var sourceGeneration = _source.SnapshotGeneration;
        var header = _source.ReadHeader(windowEnd) with { SamplerGeneration = samplerGeneration };
        _memory.EnsureSession(header.TerritoryId, header.RuntimeSessionId);
        if (_source.TryReadUserTargetObservation(out var observation))
            _memory.Observe(observation, header.TerritoryId, header.RuntimeSessionId);

        // 事件批永不导致跳帧：来源缺失/截断/序号断档由 Loss 表达；窗口边界无条件推进，跳帧不留窗口空洞。
        var events = CopyEvents(buffer, windowStart, windowEnd);
        _windowEndMs = windowEnd;

        var player = _source.ReadPlayer();
        if (player is not { } playerValue || !Valid(playerValue))
            return Skip(counters => counters with { SkippedNoPlayer = counters.SkippedNoPlayer + 1 });

        if (!_source.TryCopyEntities(buffer.Entities, out var entityCount) || entityCount < 0)
            return Skip(counters => counters with { SkippedSourceFault = counters.SkippedSourceFault + 1 });
        if (entityCount > buffer.Entities.Length)
            return Skip(counters => counters with { SkippedCapacityOverflow = counters.SkippedCapacityOverflow + 1 });
        if (!_source.TryCopyParty(buffer.Party, out var partyCount) || partyCount < 0)
            return Skip(counters => counters with { SkippedSourceFault = counters.SkippedSourceFault + 1 });
        if (partyCount > buffer.Party.Length)
            return Skip(counters => counters with { SkippedCapacityOverflow = counters.SkippedCapacityOverflow + 1 });
        if (!_source.TryCopyStatuses(buffer.Statuses, out var statusCount) || statusCount < 0)
            return Skip(counters => counters with { SkippedSourceFault = counters.SkippedSourceFault + 1 });
        if (statusCount > buffer.Statuses.Length)
            return Skip(counters => counters with { SkippedCapacityOverflow = counters.SkippedCapacityOverflow + 1 });

        // 敌对列表分区：来源声明不支持时报 Unavailable（读不到 ≠ 空），此时列表相关的规则不生效；
        // 声明支持但这一帧读不出来，按既有口径——整帧跳过，绝不发布"0 个敌人"的假帧。
        var enemyList = new EnemyListSnapshot(Availability.Unavailable, default);
        if (_source.SupportsEnemyList)
        {
            if (!_source.TryCopyEnemyList(buffer.EnemyList, out var enemyCount) || enemyCount < 0)
                return Skip(counters => counters with { SkippedEnemyListFault = counters.SkippedEnemyListFault + 1 });
            if (enemyCount > buffer.EnemyList.Length)
                return Skip(counters => counters with { SkippedCapacityOverflow = counters.SkippedCapacityOverflow + 1 });
            enemyList = new EnemyListSnapshot(Availability.Available, buffer.EnemyList.AsMemory(0, enemyCount));
        }

        var plan = Volatile.Read(ref _plan);
        ReadOnlyMemory<ActionStateSnapshot> actionStates;
        if (plan.Entries.Length == 0)
        {
            // 未声明任何动作：动作状态表就是空的，不要求来源支持采样（默认实现返回 false 不是故障）。
            actionStates = ReadOnlyMemory<ActionStateSnapshot>.Empty;
        }
        else
        {
            if (!_source.TryCopyActionStates(plan.Entries, buffer.ActionStates, out var actionCount) || actionCount < 0 || actionCount != plan.Entries.Length)
                return Skip(counters => counters with { SkippedActionSamplerFault = counters.SkippedActionSamplerFault + 1 });
            // 索引是按声明顺序建的，来源必须照这个顺序回填。换 generation 后第一帧核对一次：
            // 顺序错了索引会静默查不中，那比查得慢糟得多——查不中会被当成"动作不可用"。
            if (_verifiedGeneration != samplerGeneration && !MatchesDeclaration(plan.Entries, buffer.ActionStates))
                return Skip(counters => counters with { SkippedActionSamplerFault = counters.SkippedActionSamplerFault + 1 });
            _verifiedGeneration = samplerGeneration;
            actionStates = buffer.ActionStates.AsMemory(0, actionCount);
        }

        // 量谱分区：结构不合法时**只丢这一项事实，不丢整帧**（见 `RejectGauge` 的注释）；
        // 字段取值一律照原样发布，超出已知内容上界的读数只记一笔报告。
        JobGaugePayload? gauge = null;
        if (_source.TryReadGauge(out var gaugePayload))
        {
            var rejection = RejectGauge(gaugePayload);
            if (rejection == GaugeDropReason.None)
            {
                gauge = gaugePayload;
                NoteGaugeAnomalies(gaugePayload);
            }
            else
            {
                _diagnostics = _diagnostics with
                {
                    DroppedInvalidGauge = _diagnostics.DroppedInvalidGauge + 1,
                    GaugeDrop = rejection
                };
            }
        }

        // 无当前目标/遭遇状态时用默认值发布：CurrentTarget.ObjectId 为 null、Encounter 事实全为 null，都是合法的"未知"。
        if (!_source.TryReadCurrentTarget(out var currentTarget)) currentTarget = default;
        if (!_source.TryReadEncounter(out var encounter)) encounter = default;

        // generation 变了：采样期间来源或 sampler 配置发生变化，本帧整体作废。
        if (_source.SnapshotGeneration != sourceGeneration || Volatile.Read(ref _samplerGeneration) != samplerGeneration)
            return Skip(counters => counters with { SkippedGenerationSkew = counters.SkippedGenerationSkew + 1 });

        // 状态索引每帧重建：状态表的内容每帧都在变，不像动作表那样能跨帧复用。
        // 放在这一步——跳帧分支与 generation 检查都过了，被跳掉的帧不需要建表。
        var statusIndex = StatusIndex.Build(buffer.StatusIndexBuckets, buffer.StatusIndexNext, buffer.Statuses.AsSpan(0, statusCount));

        // ExecutionWindow/两份历史由 scheduler 在包侧回调前补齐；发布帧只承载采样面。
        // 视线拒绝记忆没有"可用性"这一档：宿主没喂过它就是空的，空就是真的没有。
        var blockedCount = _rejections?.Snapshot(buffer.BlockedTargets, header.SampledAtMs) ?? 0;
        var frame = new CombatFrame(
            header,
            playerValue,
            currentTarget,
            buffer.Party.AsMemory(0, partyCount),
            buffer.Entities.AsMemory(0, entityCount),
            buffer.Statuses.AsMemory(0, statusCount),
            gauge,
            actionStates,
            encounter,
            default,
            events,
            default,
            default,
            _memory.Snapshot,
            plan.Index,
            statusIndex)
        {
            EnemyList = enemyList,
            BlockedTargets = buffer.BlockedTargets.AsMemory(0, blockedCount)
        };
        callback(frame);
        Published();
        // 只在真正投递之后才让来源清掉待投递事件；callback 抛异常时不会走到这里，事件下帧重发。
        _source.OnPublished();
        return true;
    }

    // 记一次跳帧并返回 false；不触碰已拷贝的缓冲内容。
    private bool Skip(Func<FramePublishDiagnostics, FramePublishDiagnostics> bump)
    {
        _diagnostics = bump(_diagnostics) with { SkippedFrames = _diagnostics.SkippedFrames + 1 };
        return false;
    }

    // 记一次成功发布。
    private void Published() => _diagnostics = _diagnostics with { PublishedFrames = _diagnostics.PublishedFrames + 1 };

    private CombatEventBatch CopyEvents(Buffer buffer, long windowStart, long windowEnd)
    {
        var count = _source.CopyEvents(windowStart, windowEnd, buffer.Events, out var loss);
        if (count < 0)
        {
            count = 0;
            loss = new EventLoss(EventLossKind.Unavailable, "CapacityExceeded");
        }

        var copied = Math.Min(count, buffer.Events.Length);
        if (count > copied) loss = new EventLoss(EventLossKind.Partial, "CapacityExceeded");
        count = SortAndDeduplicate(buffer.Events, copied);
        if (loss.Kind == EventLossKind.Complete && HasSequenceGap(buffer.Events, count))
            loss = new EventLoss(EventLossKind.Partial, "SequenceGap");
        return new CombatEventBatch(windowStart, windowEnd, loss, buffer.Events.AsMemory(0, count));
    }

    // 玩家快照有效性：ObjectId 非零且位置/朝向有限，否则视为无法信任的采样。
    private static bool Valid(PlayerSnapshot value) => value.ObjectId != 0
        && (!value.PositionYalms.HasValue || IsFinite(value.PositionYalms.Value))
        && (!value.FacingRadians.HasValue || float.IsFinite(value.FacingRadians.Value));

    // 量谱载荷的**结构**合法性。返回 None 表示载荷可用，其余值说明该丢哪一项、为什么丢。
    //
    // **判定失败的方向是"丢掉量谱分区"而不是"丢掉整帧"**（`TryPublish` 把载荷留空继续发布）：
    // 量谱只是帧的一项事实，"这一项读不到/不可信"与"整帧采样不连贯"是两件事——后者才是 generation
    // 复查要管的东西。整帧跳过的代价很大：一条编错的字段上界（`Repertoire <= 3`，而 Army's Paeon
    // 的合法上限是 4）会让整场战斗静默 37 秒。
    //
    // 因此这里**只放结构**，一条内容知识都不放：
    //
    //   * **不给任何职业发明数值上界**。"层数不超过几 / 资源不超过几"是内容知识，编错一个上界的代价
    //     就是那个职业一帧都收不到（今天已经有过一次），而收益只是一个今天并不存在的撕裂读检测
    //     （真正的连贯性检测走 SnapshotGeneration）。要盯离谱读数就写进诊断计数，**不许**变成判定：
    //     `NoteGaugeAnomalies` 只报不拦，`CombatContractsTests.GaugeReadingsBeyondKnownContentBoundsAreReportedWithoutGating`
    //     钉着这条，谁把上界改回判定就当场变红。
    //   * **不给各职业加"看起来像校验"的死检查**。枚举值归一化（`JobGaugeMapping` 的 `MapSong`/`MapCoda`
    //     把认不出的来源取值映射成 `None`）与计时钳非负（`Ms`）都在来源那一侧做完了，所以
    //     "`Enum.IsDefined` 一下 / 判负数"永远不会失败——写在这里只会让人以为这里有校验。
    private static GaugeDropReason RejectGauge(in JobGaugePayload value)
    {
        if (value.SchemaVersion != JobGaugeMapping.PayloadSchemaVersion)
            return GaugeDropReason.SchemaVersion;
        if (!Enum.IsDefined(value.Kind))
            return GaugeDropReason.UndefinedKind;
        if (!SlotFilledForKind(value))
            return GaugeDropReason.SlotMismatch;
        if (!SingleSlot(value))
            return GaugeDropReason.MultipleSlots;
        return GaugeDropReason.None;
    }

    // 槽位一致性：种类对应的那个槽位必须非空。青魔在游戏侧没有量谱分区，所以 `_ => false`——
    // 它永远不该出现在载荷里，而"这个种类填不出槽位"正是它该被丢掉的原因。
    private static bool SlotFilledForKind(in JobGaugePayload value) => value.Kind switch
    {
        JobGaugeKind.Paladin => value.Paladin is not null,
        JobGaugeKind.Warrior => value.Warrior is not null,
        JobGaugeKind.DarkKnight => value.DarkKnight is not null,
        JobGaugeKind.Gunbreaker => value.Gunbreaker is not null,
        JobGaugeKind.WhiteMage => value.WhiteMage is not null,
        JobGaugeKind.Scholar => value.Scholar is not null,
        JobGaugeKind.Astrologian => value.Astrologian is not null,
        JobGaugeKind.Sage => value.Sage is not null,
        JobGaugeKind.Monk => value.Monk is not null,
        JobGaugeKind.Dragoon => value.Dragoon is not null,
        JobGaugeKind.Ninja => value.Ninja is not null,
        JobGaugeKind.Samurai => value.Samurai is not null,
        JobGaugeKind.Reaper => value.Reaper is not null,
        JobGaugeKind.Viper => value.Viper is not null,
        JobGaugeKind.Bard => value.Bard is not null,
        JobGaugeKind.Machinist => value.Machinist is not null,
        JobGaugeKind.Dancer => value.Dancer is not null,
        JobGaugeKind.BlackMage => value.BlackMage is not null,
        JobGaugeKind.Summoner => value.Summoner is not null,
        JobGaugeKind.RedMage => value.RedMage is not null,
        JobGaugeKind.Pictomancer => value.Pictomancer is not null,
        // 青魔在游戏侧没有量谱分区，所以永远不该出现在载荷里。
        _ => false
    };

    // 诗人诗心的已知内容上界是 4（官方职业技能表 Army's Paeon 词条："Can be stacked up to 4 times"）；
    // 灵魂之声是 0..100。这两条是**职业内容知识**，所以上界由诗人包给出，宿主只按字段名读同一份载荷再比较。
    //
    // 超出已知上界的读数**只记一笔报告，不影响发布**：字段与取值进诊断，由 `CombatRoutineService` 按门控
    // 打一条 Warning。存在理由：若只留下"量谱损坏"这一个词，就没有任何线索指向是哪个字段、值是多少，
    // 只能靠人肉读官方词条加代码才定位。
    //
    // 一帧里几个字段离谱就算几次；字段身份记"最后查到的那个"（按包给的顺序遍历）。
    private void NoteGaugeAnomalies(in JobGaugePayload value)
    {
        var pack = _gaugePackResolver(value.Kind);
        if (pack is null)
            return;

        var anomalies = 0L;
        string? field = null;
        var lastReading = 0;

        // 按索引走而不是 `foreach`：这是每帧都跑的热路径，`foreach` 走 `IReadOnlyList<T>` 接口时
        // 数组会给出一个装箱的枚举器（每帧约 32 字节），正好把"发布零分配"那条门禁打红。
        var bounds = pack.Client.GaugeBounds;
        for (var index = 0; index < bounds.Count; index++)
        {
            var bound = bounds[index];
            // 字段名是包与量谱世界之间的契约（`JobGaugeBound.Field` 与 `SimulatedGaugeFieldId` 同名）；
            // 解析不了就跳过这一条，而不是把整帧判坏。
            if (!Enum.TryParse<SimulatedGaugeFieldId>(bound.Field, out var fieldId))
                continue;
            if (!pack.World.TryReadGaugeField(value, fieldId, out var reading) || reading <= bound.Max)
                continue;

            anomalies++;
            field = bound.Field;
            lastReading = reading;
        }

        if (anomalies == 0)
            return;

        _diagnostics = _diagnostics with
        {
            GaugeAnomalies = _diagnostics.GaugeAnomalies + anomalies,
            GaugeAnomaly = field,
            GaugeAnomalyValue = lastReading
        };
    }

    // 恰好一个槽位被填。写成"数非空个数"而不是"取槽位再比"，是因为后者要把值类型装箱成 object。
    private static bool SingleSlot(in JobGaugePayload value) => FilledSlotCount(value) == 1;

    private static int FilledSlotCount(in JobGaugePayload value)
    {
        var count = 0;
        if (value.Bard is not null) count++;
        if (value.Paladin is not null) count++;
        if (value.Warrior is not null) count++;
        if (value.DarkKnight is not null) count++;
        if (value.Gunbreaker is not null) count++;
        if (value.WhiteMage is not null) count++;
        if (value.Scholar is not null) count++;
        if (value.Astrologian is not null) count++;
        if (value.Sage is not null) count++;
        if (value.Monk is not null) count++;
        if (value.Dragoon is not null) count++;
        if (value.Ninja is not null) count++;
        if (value.Samurai is not null) count++;
        if (value.Reaper is not null) count++;
        if (value.Viper is not null) count++;
        if (value.Machinist is not null) count++;
        if (value.Dancer is not null) count++;
        if (value.BlackMage is not null) count++;
        if (value.Summoner is not null) count++;
        if (value.RedMage is not null) count++;
        if (value.Pictomancer is not null) count++;
        return count;
    }

    private static bool IsFinite(System.Numerics.Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static int SortAndDeduplicate(CombatEvent[] events, int count)
    {
        if (count <= 1)
            return count;

        Array.Sort(events, 0, count, CombatEventComparer.Instance);
        var write = 0;
        for (var read = 0; read < count; read++)
        {
            if (write != 0 && SameSource(events[write - 1], events[read]))
                continue;

            events[write++] = events[read];
        }

        return write;
    }

    private static bool SameSource(CombatEvent left, CombatEvent right) => left.SourceOrdinal == right.SourceOrdinal && left.SourceSequence == right.SourceSequence;

    private static bool HasSequenceGap(CombatEvent[] events, int count)
    {
        for (var index = 1; index < count; index++)
            if (events[index - 1].SourceOrdinal == events[index].SourceOrdinal
                && events[index].SourceSequence > events[index - 1].SourceSequence + 1)
                return true;
        return false;
    }

    // 核对来源确实按声明顺序回填了动作表。只在新 generation 的第一帧跑一次，不是每帧。
    private static bool MatchesDeclaration(ActionSamplerEntry[] entries, ActionStateSnapshot[] states)
    {
        if (states.Length < entries.Length)
            return false;
        for (var index = 0; index < entries.Length; index++)
        {
            if (states[index].ActionKey != entries[index].Key)
                return false;
        }
        return true;
    }

    // 内部结构：战斗事件排序器（观测时刻 → 来源 → 序号）。
    private sealed class CombatEventComparer : IComparer<CombatEvent>
    {
        public static readonly CombatEventComparer Instance = new();

        public int Compare(CombatEvent left, CombatEvent right)
        {
            var observedAt = left.ObservedAtMs.CompareTo(right.ObservedAtMs);
            if (observedAt != 0)
                return observedAt;

            var source = left.SourceOrdinal.CompareTo(right.SourceOrdinal);
            return source != 0 ? source : left.SourceSequence.CompareTo(right.SourceSequence);
        }
    }

    // 内部结构：轮换缓冲（各分区快照数组）。
    private sealed class Buffer
    {
        public Buffer(int entityCapacity, int partyCapacity, int statusCapacity, int eventCapacity, int actionStateCapacity, int enemyListCapacity, int blockedTargetCapacity)
        {
            Entities = new EntitySnapshot[entityCapacity];
            Party = new PartyMemberSnapshot[partyCapacity];
            Statuses = new StatusSnapshot[statusCapacity];
            Events = new CombatEvent[eventCapacity];
            ActionStates = new ActionStateSnapshot[actionStateCapacity];
            EnemyList = new EnemyListEntry[enemyListCapacity];
            BlockedTargets = new BlockedTarget[blockedTargetCapacity];
            // 状态索引跟着缓冲走：两块的索引互不干扰，每帧原地重建自己那一份。
            StatusIndexBuckets = new int[StatusIndex.TableSize(statusCapacity)];
            StatusIndexNext = new int[statusCapacity];
        }

        public EntitySnapshot[] Entities { get; }
        public PartyMemberSnapshot[] Party { get; }
        public StatusSnapshot[] Statuses { get; }
        public CombatEvent[] Events { get; }
        public ActionStateSnapshot[] ActionStates { get; }
        public EnemyListEntry[] EnemyList { get; }
        public BlockedTarget[] BlockedTargets { get; }
        public int[] StatusIndexBuckets { get; }
        public int[] StatusIndexNext { get; }
    }

    // 内部结构：冻结的动作采样配置。声明条目与它的查询索引必须同生同死——分开持有就会出现
    // "表换了、索引还是旧的"这一小段窗口，而调度器恰好会在帧间持有旧帧去查。
    private sealed record ActionSamplerPlan(ActionSamplerEntry[] Entries, ActionStateIndex Index);
}
