using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 唯一 rotation 的组合入口：动作目录、两条 lane 各一个 resolver、手动控制的 UI 与命令。
/// 决策在 <see cref="BardPolicy"/> 与 <see cref="Runtime.BardResolver"/> 里，这里只做契约接线。
/// </summary>
public sealed class BardAiRotationEntry
{
    /// <summary>rotation 的稳定 id。</summary>
    public const string RotationId = "ai.bard";

    // 运行期的规划器约束集：包内唯一的一份，由 resolver 每帧重写、由候选门读取。
    private readonly PlanConstraintSet _constraints = new();
    // 时间轴来源与最后一次已投影的快照。`Create` 之后时间轴才被宿主解析出来是正常路径，
    // 所以两条 lane 每帧调一次 `RefreshTimeline`；引用没变就不重建。
    private ICombatTimeline? _timelineSource;
    private TimelineSchedule? _timelineSchedule;
    private IGameLogHost? _timelineLog;
    // 应对轴只在换了轴时应用一次；日志也按轴记，不按帧刷屏。
    private string? _responseLogKey;

    /// <summary>按给定控制状态构造策略（训练器用这个入口，保证与生产同一份实现）。</summary>
    public static BardPolicy CreatePolicy(BardControl? control = null) => BardPolicy.Create(
        new BardPolicyOptions { Control = control });

    /// <summary>
    /// 本包声明的起手 plan 集合（与生产 `Create` 里 `.Plans(...)` 的同一份数据）。
    /// 给离线跑批用：训练器要在同一套调度器里复现固定起手对照臂，不能自己抄一份序列。
    /// </summary>
    public static IReadOnlyList<PlanDefinition> CreateOpenerPlans() => BardAiPlans.Build();

    /// <summary>
    /// 构建起手 plan，并把 <paramref name="control"/> 作为每一步的复检判据：生产装配用它，
    /// 于是「起手跑到一半关爆发」能挡住后续步骤；无参重载只用在不带控制语义的场合。
    /// </summary>
    public static IReadOnlyList<PlanDefinition> CreateOpenerPlans(BardControl control) =>
        BardAiPlans.Build(control);

    /// <summary>同上，但可以整场剔除药水步（训练器 `--potion=off`）：药水不走候选域，只能在这里拿掉。</summary>
    public static IReadOnlyList<PlanDefinition> CreateOpenerPlans(bool includePotion) =>
        BardAiPlans.Build(control: null, includePotion);

    /// <summary>设置里的起手短名（`2g100` / `3g100` / `4g100`）→ plan key；未知值回退设置项缺省值。</summary>
    public static string OpenerPlanKey(string? openerSetting) => BardAiSettings.KeyForOpener(openerSetting);

    /// <summary>
    /// 这一套起手在当前手动控制下能不能整段跑完（训练器与包共用这一条判据）：序列里只要有一个动作
    /// 被关掉就整段不跑——固定序列不带候选集，mask 拦不住它。
    /// </summary>
    public static bool OpenerAllowedBy(string openerPlanKey, BardControl control) =>
        BardAiPlans.AllowedBy(openerPlanKey, control);

    /// <summary>不带宿主能力的构造：测试与工具用，控制面仍可用（只是没有聊天反馈）。</summary>
    public Rotation Create() => Create(new BardControl(), null);

    /// <summary>
    /// 生产装配。<paramref name="control"/> 由包入口持有并跨 rotation 重建复用：玩家按下的「临时关爆发」
    /// 不该因为一次热重载就被悄悄清掉。决策出口只有一个 <see cref="BardPolicy"/>，宿主可用
    /// <c>IPolicyProvider</c> 注入显式策略。
    /// </summary>
    public Rotation Create(BardControl control, ICombatRoutineHostAbilities? host)
    {
        var policy = CreatePolicy(control, host);
        var commands = new BardAiCommands(control, host);
        return Rotation.Create()
            .ActionCatalog(BardActions.Catalog)
            .Mitigation(BardAiCommands.SelectMitigation)
            // 生产装配不声明固定起手 plan；开打前预铺 DoT 等动作由 owner 在预拉窗口内签出。
            .Resolver(ResolverLane.Gcd, "policy", (frame, context) =>
            {
                RefreshTimeline(policy);
                return policy.ResolveGcd(frame, context);
            })
            .Resolver(ResolverLane.Ogcd, "policy", (frame, context) =>
            {
                RefreshTimeline(policy);
                return policy.ResolveOgcd(frame, context);
            })
            // 热键绑的两个命名命令（「临时关爆发/DoT」）：mutation 只能写固定值，表达不了时长。
            .Command(commands.SuppressBurst)
            .Command(commands.SuppressDot)
            // 时间轴仍可按指定时刻请求四种防御动作；它们不参与伤害打分，也不进 L2 的位表。
            .Command(commands.Troubadour)
            .Command(commands.NaturesMinne)
            .Command(commands.WardensPaean)
            .Command(commands.ArmsLength)
            // 统一 ACR 控制面标准命令名（共享同一套防御请求逻辑）。
            .Command("mit.party.troubadour", commands.Troubadour)
            .Command("mit.party.natures_minne", commands.NaturesMinne)
            .Command("util.cleanse.wardens_paean", commands.WardensPaean)
            .Command("util.anti_kb", commands.ArmsLength)
            .Ui(BardAiSettings.Ui)
            // 被选中/重开一场时清掉「首次观测时刻」，否则时间特征会沿用上一场的起点。
            .OnEnter(_ => ResetForNewRotation(policy));
    }

    // 独立成方法给测试/工具注入假宿主用：装配结果（时间轴）与 `Create` 是同一份。
    internal BardPolicy CreatePolicy(BardControl control, ICombatRoutineHostAbilities? host)
    {
        _timelineSource = host?.Services.Get<ICombatTimeline>();
        _timelineLog = host?.Log;
        _timelineSchedule = _timelineSource?.Current;
        BardPolicyOptions options = new()
        {
            Control = control,
            Timeline = BardTimelineAdapter.From(_timelineSchedule),
            // 约束链的生产端：集合由 `BardResolver.Refresh` 每帧从 `control` 重写（先清过期、再重新贡献），
            // 于是「热键按下 → 下一帧 `IsLegal` 就看得见」是一条真链。
            Constraints = _constraints,
        };
        var policy = BardPolicy.Create(options);
        ApplyResponse(policy, _timelineSchedule);
        LogTimelineState(_timelineSchedule, initial: true);
        return policy;
    }

    private void ResetForNewRotation(BardPolicy policy)
    {
        policy.Reset();
        // 重新进 rotation 时让下一帧重新投影时间轴：宿主可能已经换了一场或换了一份轴。
        _timelineSchedule = null;
        _responseLogKey = null;
        policy.ReplaceTimeline(BardTimeline.Empty);
    }

    // 每帧比较引用，变了才重建 `BardTimeline`；日志只在切换时打一条。
    private void RefreshTimeline(BardPolicy policy)
    {
        if (_timelineSource is null)
            return;
        var schedule = _timelineSource.Current;
        if (ReferenceEquals(schedule, _timelineSchedule))
            return;

        _timelineSchedule = schedule;
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        ApplyResponse(policy, schedule);
        LogTimelineState(schedule, initial: false);
    }

    // 应对轴随快照一起送达（宿主读文件，包只翻译）：命中则用它的排班与两个容差替换出厂值。
    // 哈希在这里再验一次——加载方已按「贴窗之前的副本轴」验过，这里用空窗口还原同一份文本；
    // 对不上（换了副本轴、版本不同、共享目录混放）就保持出厂，绝不按错的窗/歌轴开打。
    private void ApplyResponse(BardPolicy policy, TimelineSchedule? schedule)
    {
        if (schedule is null)
            return;

        var payload = schedule.ResponsePayload;
        var expected = BardResponseHash.Of(schedule.WithBurstWindows([]));
        var key = payload is null ? "none" : $"{payload.ScheduleHash}/{payload.Origin}";
        if (string.Equals(key, _responseLogKey, StringComparison.Ordinal))
            return;
        _responseLogKey = key;

        if (payload is null)
        {
            _timelineLog?.Info("Bard AI: timeline has no response axis; policy uses the factory schedule.");
            return;
        }

        BardResponse response;
        try
        {
            response = BardResponseReader.Read(payload.RawJson, payload.Origin);
        }
        catch (FormatException exception)
        {
            _timelineLog?.Warning(
                $"Bard AI: response axis {payload.Origin} could not be parsed ({exception.Message}); keeping the factory schedule.");
            return;
        }

        if (!string.Equals(response.ScheduleHash, expected, StringComparison.Ordinal))
        {
            _timelineLog?.Warning(
                $"Bard AI: response axis {response.FightId} was solved for schedule {response.ScheduleHash}, "
                + $"but this timeline hashes to {expected}; keeping the factory schedule.");
            return;
        }

        if (!BardResponseMapper.TryMap(response, out var plan, out var parameters, out var reason))
        {
            _timelineLog?.Warning(
                $"Bard AI: response axis {response.FightId} could not be translated ({reason}); keeping the factory schedule.");
            return;
        }

        policy.ReplaceSchedule(plan, parameters);
        _timelineLog?.Info($"Bard AI: response axis {response.FightId} applied (schedule {response.ScheduleHash}).");
    }

    private void LogTimelineState(TimelineSchedule? schedule, bool initial)
    {
        if (_timelineLog is not { } log)
            return;
        if (_timelineSource is null)
        {
            log.Info("Bard AI: ICombatTimeline is not registered; timeline input stays empty (reactive behaviour).");
            return;
        }

        if (schedule is null)
        {
            log.Info(initial
                ? "Bard AI: no active timeline at rotation creation; will re-check each frame."
                : "Bard AI: active timeline cleared; timeline input is empty.");
            return;
        }

        log.Info($"Bard AI: timeline active ({schedule.Segments.Count} windows, {schedule.Targets.Count} targets, length={schedule.LengthMs}ms).");
    }
}
