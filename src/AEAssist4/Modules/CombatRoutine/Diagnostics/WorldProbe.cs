using System.Text;
using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// 真机世界探针：把 ACR 每一帧**实际看到的世界**写成 `WORLD` 前缀的结构化日志，供事后对照离线模拟环境。
//
// ## 它回答的是什么问题
//
// 模拟环境（`test/AEAssist4.Simulation`）里的复唱、动画锁、射程、量谱、状态、目标几何全部来自一份
// 手写模型。模型与真机不一致时，模拟器给出的结论在真机上不成立，而这类偏差**不会被任何测试自动抓到**
// （测试全跑在模拟环境里）。探针把真机上同一批读数按同一套字段写出来，于是"模拟器哪里不真实"从
// 一句感觉变成一个可以逐字段比对的差异。
//
// ## 为什么读帧而不是直接读游戏
//
// ACR 看到的就是 `CombatFrame`。探针读帧，等于记录"决策的输入"，而不是另采一份可能不同源的事实——
// 本仓反复记档的那条"同一批事实两个答案"在这里同样成立。只有帧里没有的几样东西例外：
// `IMemApiAction.AnimationLock`（动画锁的实时值）、`IMemApiAura.IsPlayerOccupied`（帧外门控），
// 以及提交那一瞬间的原始读数（提交发生在帧被消费的过程中）。
//
// ## 输出约定
//
// * 每次 `ObserveFrame` 至多产出一条 `tick`（另有 `cd`），按 `ProbeSettings.SampleIntervalMs` 限流；
//   其余是事件驱动（一次提交一行、一个动作事件一行、一次动画锁结束一行）。
// * 全部字段名与格式在 `WorldProbeLines` 一处定义。**改 token 名等于改分析脚本。**
// * 禁用时每帧只做一次布尔判断，不分配、不读接口。
// * 任何一处读取失败都只让那一行少一个字段（写成 `-`），**绝不让探针把战斗链打断**——
//   所有入口都自带 try/catch 与限流的故障日志。
//
// ## 怎么用它
//
// 真机跑一轮 → 取 `Log/Log-*.log` 里 `WORLD ` 开头的行 → 与模拟器 `--combat-run` 的同名行逐字段比。
// 操作说明与字段表见 `docs/world-probe.md`。
[Service(typeof(IWorldProbe))]
public sealed class WorldProbe : IWorldProbe
{
    // 等不到动作事件就报 `miss` 的时长。与调度器的 attempt 超时窗口（3000ms）同一个数：
    // 两处对不上的话，要么探针先报"没认出来"而调度器还在等，要么反过来。
    private const int AcceptWindowMs = 3_000;

    // 待确认提交表与汇总表的容量。提交表只需要覆盖最近几秒，32 条远大于 3 秒内可能提交的动作数；
    // 汇总表按动作 id 记账（一场战斗的动作品种数远小于这个数），超出只影响 summary 的条目数。
    private const int PendingCapacity = 32;
    private const int SummaryActionCapacity = 24;
    private const int StatusCapacity = 48;

    // 九天连箭。只用于给 `songProc.source` 归因：同帧出现这一发就是 `ea`。
    // 这个 id 与 `SimulatedActionSpecs.BardDefaults` 里那一条是同一个事实，改技能表时要一起核。
    private const uint EmpyrealArrowId = 3558;

    private readonly Configuration _configuration;
    private readonly IMemApiAction _actions;
    private readonly IMemApiAura _auras;

    // 环境变量覆盖：`AEASSIST_PROBE=0` 整份关掉、`=1` 强制打开（优先于配置）。
    // 存在的理由是"用户把日志交回来"这条流程里，改配置文件比设一次环境变量麻烦。
    private readonly bool? _environmentOverride;

    private readonly StringBuilder _builder = new(2048);
    private readonly List<PendingUse> _pending = new(PendingCapacity);
    private readonly Dictionary<uint, ActionTally> _tallies = new();
    private readonly LogOnceSet _faultOnce;
    private readonly LogPeriodicGate _faultRepeat;
    private readonly LogChangeGate _blockedGate;

    private bool _started;
    private long _lastFrameMs;
    private long _lastSampleMs;
    private long _lastTickMs;
    private long _intervalMaxGapMs;
    private long _intervalGapSumMs;
    private int _intervalFrames;
    private long _sessionMaxGapMs;
    private int _ticks;
    private int _uses;
    private int _accepts;
    private int _misses;

    // 动画锁追踪：从"锁从 0 变成非 0"到"回到 0"算一段。真机上正是这段决定了 GCD 会不会被推后。
    private bool _lockActive;
    private long _lockStartedMs;
    private float _lockPeakMs;
    private long _lockGcdRemainingAtStart;
    private long _lockGcdDurationAtStart;
    private long _lockCycleAtStart;
    private uint _lockActionId;
    private string _lockActionKey = string.Empty;

    // 门控/遭遇的变化检测。`flags` 行只在真的变了的时候出现，所以它同时也是"副本/战斗状态时间轴"。
    private int _flagMask;
    private uint _lastTerritory;
    private uint _lastContent;
    private byte? _lastWeather;
    private bool _flagsSeeded;

    // 状态集合的成员指纹（不看剩余时间，那个每帧都在减少）。
    private int _playerStatusPrint;
    private int _targetStatusPrint;
    private bool _statusSeeded;

    // 量谱变化的形状指纹（歌/灵魂之声/诗心/尾声）。剩余时间每秒都在减，不能参与比较。
    private bool _gaugeSeeded;
    private JobGaugeKind _lastGaugeKind;
    private BardSong _lastSong;
    private BardSong _lastLastSong;
    private byte _lastSoulVoice;
    private byte _lastRepertoire;
    private BardCoda _lastCoda1;
    private BardCoda _lastCoda2;
    private BardCoda _lastCoda3;

    // 最近一条联动行的时刻（只用于算两次量谱变化之间的 `dt`）。
    private long _lastLinkMs;

    // 当前这首歌的起点与判定序号（`songProc` 用）。探针从第一次看到这首歌开始算，不是游戏里的绝对起点；
    // 切歌时归零。这是探针自己的计数，不是从帧上读的机制事实。
    private long _songStartedMs;
    private int _songCheckIndex;

    // 上一帧的 GCD 总时长（`muse` 用）。-1 = 还没读到过。GCD 时长只在速度变化时变，
    // 所以"变了"就是"有一层加速上/下了"。
    private long _lastGcdDurationMs = -1;

    // 最近一次提交的动作，供动画锁段落与 `songProc`/`link` 的来源归因。
    private uint _lastUsedId;
    private string _lastUsedKey = string.Empty;
    private long _lastUsedAtMs;
    private Contracts.ActionKind _lastUsedKind;

    public WorldProbe(Configuration configuration, IMemApiAction actions, IMemApiAura auras)
    {
        _configuration = configuration;
        _actions = actions;
        _auras = auras;
        _environmentOverride = ParseEnvironmentOverride(Environment.GetEnvironmentVariable("AEASSIST_PROBE"));
    }

    /// <summary>设置入口。配置里关掉或环境变量 `AEASSIST_PROBE=0` 时，探针只剩每帧一次布尔判断。</summary>
    private ProbeSettings Settings => _configuration.Probe ??= new ProbeSettings();

    private bool IsEnabled => _environmentOverride ?? Settings.Enabled;

    /// <summary>一帧结束时调用（`CombatRoutineService.RunFrame` 的末尾）。读取的都是本帧已发布的事实。</summary>
    public void ObserveFrame(in CombatFrame frame, IReadOnlyDictionary<string, SettingValue>? settings = null)
    {
        if (!IsEnabled)
            return;
        try
        {
            ObserveFrameCore(frame, settings);
        }
        catch (Exception exception)
        {
            ReportFault("frame", exception, frame.Header.SampledAtMs);
        }
    }

    /// <summary>
    /// 一次动作真的交给了游戏（`TryUseAction` 之后）时调用。记录提交瞬间的全部原始读数，
    /// 包括"为什么它是可用的"——这些读数正是模拟环境需要复刻的那一份。
    /// </summary>
    public void ObserveUse(in ActionIntent intent, uint actualId, in ResolvedActionTarget target, ActionUseResult result, in CombatFrame frame,
        IReadOnlyDictionary<string, SettingValue>? settings = null)
    {
        if (!IsEnabled)
            return;
        try
        {
            var now = frame.Header.SampledAtMs;
            var builder = WorldProbeLines.Begin(_builder, "use", now);
            WorldProbeLines.Field(builder, "key", intent.ActionKey.Value);
            WorldProbeLines.Field(builder, "id", actualId);
            WorldProbeLines.Field(builder, "kind", intent.Kind.ToString());
            WorldProbeLines.Field(builder, "lane", intent.Lane.ToString());
            WorldProbeLines.Field(builder, "weave", intent.Weave.ToString());
            WorldProbeLines.Field(builder, "source", intent.Source);
            WorldProbeLines.Field(builder, "target", WorldProbeLines.DescribeTarget(target));
            WorldProbeLines.Field(builder, "ok", result.Succeeded);
            WorldProbeLines.Field(builder, "fail", result.Succeeded ? "none" : result.FailureKind.ToString());
            AppendActionFacts(builder, actualId, target, frame, null, intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion);
            Emit(builder);

            _uses++;
            if (result.Succeeded)
            {
                Remember(intent, actualId, now);
                Tally(intent, actualId, frame);
            }

            if (intent.Kind == Contracts.ActionKind.Gcd && frame.Encounter.InCombat == true && ShouldTraceMachinistAoe(frame))
                EmitMachinistAoe(frame, settings, "use", intent.ActionKey.Value, actualId);
        }
        catch (Exception exception)
        {
            ReportFault("use", exception, frame.Header.SampledAtMs);
        }
    }

    /// <summary>
    /// 一次提交在 `ValidateLive` 被挡下时调用。与 `use` 行共用同一套原始读数，
    /// 差别只在 `code=`：它回答"想动、但游戏说不行，是哪一条不行"。
    /// </summary>
    public void ObserveBlocked(string code, in ActionIntent intent, uint actualId, in ResolvedActionTarget target, in CombatFrame frame, ActionRangeCheck rangeCheck,
        IReadOnlyDictionary<string, SettingValue>? settings = null)
    {
        if (!IsEnabled)
            return;
        try
        {
            var now = frame.Header.SampledAtMs;
            var key = (actualId.GetHashCode() * 397) ^ code.GetHashCode();
            if (!_blockedGate.ShouldLog(key, now, 2_000, out var suppressed))
                return;

            var builder = WorldProbeLines.Begin(_builder, "blocked", now);
            WorldProbeLines.Field(builder, "code", code);
            WorldProbeLines.Field(builder, "key", intent.ActionKey.Value);
            WorldProbeLines.Field(builder, "id", actualId);
            WorldProbeLines.Field(builder, "kind", intent.Kind.ToString());
            WorldProbeLines.Field(builder, "source", intent.Source);
            WorldProbeLines.Field(builder, "target", WorldProbeLines.DescribeTarget(target));
            WorldProbeLines.Field(builder, "suppressed", suppressed);
            AppendActionFacts(builder, actualId, target, frame, rangeCheck, intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion);
            Emit(builder);

            if (intent.Kind == Contracts.ActionKind.Gcd && frame.Encounter.InCombat == true && ShouldTraceMachinistAoe(frame))
                EmitMachinistAoe(frame, settings, "blocked", intent.ActionKey.Value, actualId);
        }
        catch (Exception exception)
        {
            ReportFault("blocked", exception, frame.Header.SampledAtMs);
        }
    }

    /// <summary>会话结束前调用（`CoreEntry.Dispose`，此时日志 sink 还活着）。</summary>
    public void FlushSummary()
    {
        if (!IsEnabled || !_started)
            return;
        try
        {
            var builder = WorldProbeLines.Begin(_builder, "stop", _lastFrameMs);
            WorldProbeLines.Field(builder, "ticks", _ticks);
            WorldProbeLines.Field(builder, "uses", _uses);
            WorldProbeLines.Field(builder, "accepts", _accepts);
            WorldProbeLines.Field(builder, "misses", _misses);
            WorldProbeLines.Field(builder, "gapMaxMs", _sessionMaxGapMs);
            builder.Append(" | actions=");
            var index = 0;
            foreach (var pair in _tallies.OrderByDescending(candidate => candidate.Value.Count))
            {
                if (index++ >= SummaryActionCapacity)
                    break;
                if (index > 1)
                    builder.Append(';');
                var tally = pair.Value;
                builder.Append(tally.Key).Append(':')
                    .Append(pair.Key).Append(':')
                    .Append(tally.Count).Append(':')
                    .Append(tally.LockPeak).Append(':')
                    .Append(tally.GcdMin == long.MaxValue ? "-" : tally.GcdMin.ToString(WorldProbeLines.Invariant)).Append(':')
                    .Append(tally.GcdMax == long.MinValue ? "-" : tally.GcdMax.ToString(WorldProbeLines.Invariant)).Append(':')
                    .Append(tally.Duration).Append(':')
                    .Append(tally.Range < 0 ? "-" : tally.Range.ToString("F2", WorldProbeLines.Invariant)).Append(':')
                    .Append(tally.CastMs);
            }

            if (index == 0)
                builder.Append("none");
            Emit(builder);
        }
        catch (Exception exception)
        {
            ReportFault("summary", exception, _lastFrameMs);
        }
    }

    private void ObserveFrameCore(in CombatFrame frame, IReadOnlyDictionary<string, SettingValue>? settings)
    {
        var now = frame.Header.SampledAtMs;
        if (!_started)
        {
            _started = true;
            EmitStart(now);
        }

        AccumulateFrameGap(now);
        TrackAnimationLock(frame, now);
        TrackFlags(frame, now);
        TrackStatuses(frame, now);
        TrackGauge(frame, now);
        EmitEvents(frame, now, settings);
        ExpirePending(now);

        var interval = Math.Clamp(Settings.SampleIntervalMs, 250, 60_000);
        if (_lastSampleMs == 0 || now - _lastSampleMs >= interval)
        {
            EmitTick(frame, now);
            EmitCooldowns(frame, now);
            _lastSampleMs = now;
            _lastTickMs = now;
            _intervalMaxGapMs = 0;
            _intervalGapSumMs = 0;
            _intervalFrames = 0;
        }

        _lastFrameMs = now;
    }

    private void EmitStart(long now)
    {
        var builder = WorldProbeLines.Begin(_builder, "start", now);
        WorldProbeLines.Field(builder, "version", typeof(WorldProbe).Assembly.GetName().Version?.ToString() ?? "-");
        WorldProbeLines.Field(builder, "intervalMs", Settings.SampleIntervalMs);
        WorldProbeLines.Field(builder, "statuses", Settings.IncludeStatuses);
        WorldProbeLines.Field(builder, "logLevel", CoreLogger.MinimumLevel.ToString());
        WorldProbeLines.Field(builder, "mchAoe", _configuration.CombatRoutine.VerboseLog);
        WorldProbeLines.Field(builder, "env", _environmentOverride?.ToString() ?? "config");
        builder.Append(" | baseDir=").Append(App.BaseDirectory);
        Emit(builder);
    }

    private void EmitTick(in CombatFrame frame, long now)
    {
        var builder = WorldProbeLines.Begin(_builder, "tick", now);
        WorldProbeLines.Field(builder, "dt", _lastTickMs == 0 ? 0 : now - _lastTickMs);
        WorldProbeLines.Field(builder, "frames", _intervalFrames);
        WorldProbeLines.Field(builder, "gapMaxMs", _intervalMaxGapMs);
        WorldProbeLines.Field(builder, "gapAvgMs", _intervalFrames == 0 ? 0f : (float)((double)_intervalGapSumMs / _intervalFrames));
        builder.Append(" | session=").Append(frame.Header.RuntimeSessionId);
        WorldProbeLines.AppendWindow(builder, frame.ExecutionWindow);
        WorldProbeLines.AppendPlayer(builder, frame.Player);
        WorldProbeLines.AppendTarget(builder, frame);
        WorldProbeLines.AppendEncounter(builder, frame.Encounter, IsOccupied());
        WorldProbeLines.AppendGauge(builder, frame.JobGauge);
        WorldProbeLines.AppendFrameCounts(builder, frame);
        Emit(builder);
        _ticks++;
    }

    // 复唱表：只报"还在转"或"充能没满"的条目。全部条目每秒一条会把日志写得很长，
    // 而"已经转好"的条目不携带信息（它在下一次 `use` 里还有一份读数）。
    private void EmitCooldowns(in CombatFrame frame, long now)
    {
        var states = frame.ActionStates.Span;
        var count = 0;
        foreach (var state in states)
        {
            if (IsCooldownInteresting(state))
                count++;
        }

        var builder = WorldProbeLines.Begin(_builder, "cd", now);
        builder.Append(" | n=").Append(count).Append(" | entries=");
        if (count == 0)
        {
            builder.Append("none");
        }
        else
        {
            var written = 0;
            foreach (var state in states)
            {
                if (!IsCooldownInteresting(state))
                    continue;
                if (written++ > 0)
                    builder.Append(';');
                WorldProbeLines.AppendActionState(builder, state);
            }
        }

        Emit(builder);
    }

    // 只报"还在转"或"多充能未满"的条目。**单充能动作的 `CurrentCharges` 就绪时也是 0/1**
    // （游戏报的是"这一层用掉的进度"，不是"手里有几层"），拿 `current < max` 当条件会把所有 GCD
    // 都算成"充能未满"，`cd` 于是退化成整张动作表——真机实测 29 条里 20 多条是就绪的武器技。
    private static bool IsCooldownInteresting(in ActionStateSnapshot state) =>
        (state.CooldownRemainingMs ?? 0) > 0
        || (state.CurrentCharges is { } current
            && state.MaximumCharges is { } maximum
            && maximum > 1
            && current < maximum);

    private void EmitEvents(in CombatFrame frame, long now, IReadOnlyDictionary<string, SettingValue>? settings)
    {
        var batch = frame.Events;
        if (batch.Loss.Kind != EventLossKind.Complete)
        {
            var builder = WorldProbeLines.Begin(_builder, "events", now);
            WorldProbeLines.Field(builder, "loss", batch.Loss.Kind.ToString());
            WorldProbeLines.Field(builder, "reason", batch.Loss.Reason);
            WorldProbeLines.Field(builder, "n", batch.Events.Length);
            Emit(builder);
        }

        foreach (var combatEvent in batch.Events.Span)
        {
            var builder = WorldProbeLines.Begin(_builder, "accept", now);
            WorldProbeLines.Field(builder, "kind", combatEvent.Kind.ToString());
            WorldProbeLines.Field(builder, "id", combatEvent.ActionId);
            WorldProbeLines.Field(builder, "seq", combatEvent.SourceSequence);
            WorldProbeLines.Field(builder, "at", combatEvent.ObservedAtMs);
            if (combatEvent.Kind == CombatEventKind.RequestAccepted)
            {
                _accepts++;
                var match = TakePending(combatEvent.ActionId);
                WorldProbeLines.Field(builder, "pending", match is not null);
                WorldProbeLines.Field(builder, "key", match?.Key);
                if (match is { } pending)
                    WorldProbeLines.Field(builder, "lagMs", combatEvent.ObservedAtMs - pending.AtMs);
                else
                    WorldProbeLines.Field(builder, "lagMs", (long?)null);
            }

            var window = frame.ExecutionWindow;
            builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(WorldProbeLines.Invariant) ?? "-")
                .Append('/').Append(window.GcdDurationMs?.ToString(WorldProbeLines.Invariant) ?? "-")
                .Append(" | lock=").Append(window.AnimationLockRemainingMs?.ToString(WorldProbeLines.Invariant) ?? "-")
                .Append(" | cycle=").Append(window.GcdCycle);
            WorldProbeLines.AppendGauge(builder, frame.JobGauge);
            Emit(builder);

            // 手动施放没有 ACR 决策帧；用动作序号事件所在的帧单独标记，便于和服务器命中对照。
            if (combatEvent.ActorObjectId == frame.Player.ObjectId && combatEvent.ErrorCode == ErrorCode.None
                && combatEvent.Kind is CombatEventKind.RequestAccepted or CombatEventKind.ActionEffect
                && combatEvent.ActionId is MachinistJobFacts.SpreadShot or MachinistJobFacts.Scattergun
                    or MachinistJobFacts.AutoCrossbow or MachinistJobFacts.Bioblaster
                && ShouldTraceMachinistAoe(frame))
                EmitMachinistAoe(frame, settings, "observed", null, combatEvent.ActionId, combatEvent.SourceSequence);
        }
    }

    private bool ShouldTraceMachinistAoe(in CombatFrame frame) =>
        frame.Player.JobId == JobId.Machinist && _configuration.CombatRoutine.VerboseLog;

    private void EmitMachinistAoe(in CombatFrame frame, IReadOnlyDictionary<string, SettingValue>? settings,
        string source, string? key, uint actualId, ulong? sequence = null)
    {
        var builder = WorldProbeLines.Begin(_builder, "mchAoe", frame.Header.SampledAtMs);
        WorldProbeLines.Field(builder, "source", source);
        WorldProbeLines.Field(builder, "key", key);
        WorldProbeLines.Field(builder, "id", actualId);
        WorldProbeLines.Field(builder, "seq", sequence);
        var enabled = settings is not null && settings.TryGetValue("aoe", out var setting) && setting.Kind == SettingValueKind.Bool
            ? setting.Bool : (bool?)null;
        WorldProbeLines.Field(builder, "aoe", enabled);
        WorldProbeLines.AppendMachinistAoeFrame(builder, frame);
        Emit(builder);
    }

    private void TrackAnimationLock(in CombatFrame frame, long now)
    {
        if (!TryRead(() => _actions.AnimationLock, out var lockMs))
            return;

        if (lockMs > 0.5f)
        {
            if (!_lockActive)
            {
                _lockActive = true;
                _lockStartedMs = now;
                _lockPeakMs = lockMs;
                _lockGcdRemainingAtStart = frame.ExecutionWindow.GcdRemainingMs ?? -1;
                _lockGcdDurationAtStart = frame.ExecutionWindow.GcdDurationMs ?? -1;
                _lockCycleAtStart = frame.ExecutionWindow.GcdCycle;
                _lockActionId = _lastUsedId;
                _lockActionKey = _lastUsedKey;
            }
            else if (lockMs > _lockPeakMs)
            {
                _lockPeakMs = lockMs;
            }

            return;
        }

        if (!_lockActive)
            return;
        _lockActive = false;
        var builder = WorldProbeLines.Begin(_builder, "lock", now);
        WorldProbeLines.Field(builder, "id", _lockActionId);
        WorldProbeLines.Field(builder, "key", _lockActionKey);
        WorldProbeLines.Field(builder, "peak", _lockPeakMs);
        WorldProbeLines.Field(builder, "spanMs", now - _lockStartedMs);
        builder.Append(" | gcdStart=").Append(_lockGcdRemainingAtStart).Append('/').Append(_lockGcdDurationAtStart)
            .Append(" | gcdEnd=").Append(frame.ExecutionWindow.GcdRemainingMs ?? -1).Append('/').Append(frame.ExecutionWindow.GcdDurationMs ?? -1)
            .Append(" | cycleStart=").Append(_lockCycleAtStart)
            .Append(" | cycleEnd=").Append(frame.ExecutionWindow.GcdCycle);
        Emit(builder);
        if (_tallies.TryGetValue(_lockActionId, out var tally) && (long)_lockPeakMs > tally.LockPeak)
            tally.LockPeak = (long)_lockPeakMs;
    }

    private void TrackFlags(in CombatFrame frame, long now)
    {
        var encounter = frame.Encounter;
        var occupied = IsOccupied();
        var mask = (encounter.InCombat == true ? 1 : 0)
                   | (encounter.InBossBattle == true ? 2 : 0)
                   | (encounter.InMission == true ? 4 : 0)
                   | (encounter.InDeepDungeon == true ? 8 : 0)
                   | (encounter.IsPvp == true ? 16 : 0)
                   | (encounter.IsHighEndDuty == true ? 32 : 0)
                   | (encounter.IsLevelSynced == true ? 64 : 0)
                   | (encounter.IsBetweenAreas == true ? 128 : 0)
                   | (occupied ? 256 : 0)
                   | (encounter.CountdownRemainingMs is not null ? 512 : 0)
                   | (encounter.DutyState == DutyState.InProgress ? 1024 : 0)
                   | (encounter.DutyState == DutyState.Complete ? 2048 : 0);
        var territory = encounter.TerritoryId ?? 0;
        var content = encounter.ContentId ?? 0;
        var weather = encounter.WeatherId;
        if (_flagsSeeded && mask == _flagMask && territory == _lastTerritory && content == _lastContent && weather == _lastWeather)
            return;

        _flagsSeeded = true;
        _flagMask = mask;
        _lastTerritory = territory;
        _lastContent = content;
        _lastWeather = weather;

        var builder = WorldProbeLines.Begin(_builder, "flags", now);
        WorldProbeLines.AppendEncounter(builder, encounter, occupied);
        Emit(builder);
    }

    private void TrackStatuses(in CombatFrame frame, long now)
    {
        if (!Settings.IncludeStatuses)
            return;

        var statuses = frame.Statuses.Span;
        var playerId = frame.Player.ObjectId;
        var targetId = frame.CurrentTarget.ObjectId ?? frame.Player.CurrentTargetObjectId ?? 0;
        var playerPrint = WorldProbeLines.StatusFingerprint(statuses, playerId, 17);
        var targetPrint = targetId == 0 ? 0 : WorldProbeLines.StatusFingerprint(statuses, targetId, 31);
        if (_statusSeeded && playerPrint == _playerStatusPrint && targetPrint == _targetStatusPrint)
            return;

        _statusSeeded = true;
        _playerStatusPrint = playerPrint;
        _targetStatusPrint = targetPrint;

        var builder = WorldProbeLines.Begin(_builder, "status", now);
        WorldProbeLines.AppendStatuses(builder, "player", statuses, playerId, playerId, StatusCapacity);
        if (targetId != 0)
            WorldProbeLines.AppendStatuses(builder, "target", statuses, targetId, playerId, StatusCapacity);
        Emit(builder);
    }

    private void TrackGauge(in CombatFrame frame, long now)
    {
        if (frame.JobGauge is not { } payload)
            return;

        if (payload.Bard is not { } bard)
        {
            if (_gaugeSeeded && payload.Kind == _lastGaugeKind)
                return;
            _gaugeSeeded = true;
            _lastGaugeKind = payload.Kind;
            var builder = WorldProbeLines.Begin(_builder, "gauge", now);
            WorldProbeLines.AppendGauge(builder, payload);
            Emit(builder);
            return;
        }

        var songChanged = _gaugeSeeded && bard.ActiveSong != _lastSong;
        var repertoireChanged = _gaugeSeeded && bard.Repertoire != _lastRepertoire;
        var soulChanged = _gaugeSeeded && bard.SoulVoice != _lastSoulVoice;
        var changed = !_gaugeSeeded
                      || payload.Kind != _lastGaugeKind
                      || songChanged
                      || repertoireChanged
                      || soulChanged
                      || bard.LastSong != _lastLastSong
                      || bard.Coda1 != _lastCoda1
                      || bard.Coda2 != _lastCoda2
                      || bard.Coda3 != _lastCoda3;
        var previousRepertoire = _lastRepertoire;
        var previousSoul = _lastSoulVoice;
        var previousGcdDuration = _lastGcdDurationMs;
        var seeded = _gaugeSeeded;
        _gaugeSeeded = true;
        _lastGaugeKind = payload.Kind;
        _lastSong = bard.ActiveSong;
        _lastLastSong = bard.LastSong;
        _lastSoulVoice = bard.SoulVoice;
        _lastRepertoire = bard.Repertoire;
        _lastCoda1 = bard.Coda1;
        _lastCoda2 = bard.Coda2;
        _lastCoda3 = bard.Coda3;

        if (songChanged || !seeded)
        {
            _songStartedMs = now;
            _songCheckIndex = 0;
        }

        var gcdDuration = frame.ExecutionWindow.GcdDurationMs;
        var gcdDurationChanged = previousGcdDuration >= 0 && gcdDuration is { } currentDuration && currentDuration != previousGcdDuration;
        if (gcdDuration is { } duration)
            _lastGcdDurationMs = duration;

        if (changed)
        {
            var gaugeLine = WorldProbeLines.Begin(_builder, "gauge", now);
            WorldProbeLines.AppendGauge(gaugeLine, payload);
            Emit(gaugeLine);

            if (repertoireChanged && bard.Repertoire > previousRepertoire && bard.ActiveSong != BardSong.None)
            {
                _songCheckIndex++;
                EmitSongProc(now, bard, previousRepertoire, previousSoul);
            }
        }

        // GCD 时长单变（歌/诗心都没变）也是一层加速上/下，必须单独记一行。
        if (seeded && (songChanged || repertoireChanged || gcdDurationChanged))
            EmitMuse(now, bard, gcdDuration);

        if (changed && seeded && (songChanged || repertoireChanged || soulChanged))
            EmitLink(frame, now, bard, bard.Repertoire - previousRepertoire, bard.SoulVoice - previousSoul);
    }

    // 一次诗心判定：前后读数 + 同帧动作归因。真机用它回答"一首歌 14 还是 15 次"与"灵魂之声 +5 跟谁走"。
    private void EmitSongProc(long now, in BardGauge bard, byte previousRepertoire, byte previousSoul)
    {
        var usedSinceLastFrame = UsedSinceLastFrame();
        var builder = WorldProbeLines.Begin(_builder, "songProc", now);
        WorldProbeLines.AppendSongProc(
            builder,
            _songStartedMs == 0 ? 0 : now - _songStartedMs,
            _songCheckIndex,
            previousRepertoire,
            bard.Repertoire,
            previousSoul,
            bard.SoulVoice,
            WorldProbeLines.SongProcSource(
                usedSinceLastFrame && _lastUsedId == EmpyrealArrowId,
                usedSinceLastFrame && _lastUsedKind != Contracts.ActionKind.Gcd));
        Emit(builder);
    }

    // "自上帧以来有过一次成功提交"——不是"这一帧正好有"：真机上动作与量谱变化常常差一帧
    // （提交在 `Advance` 之前、量谱在 `Advance` 里变），按严格同帧判会把 GCD 的 +5 全标成 trait。
    private bool UsedSinceLastFrame() => _lastUsedAtMs > 0 && _lastUsedAtMs >= _lastFrameMs;

    // GCD 时长变化 = 有一层加速上/下了。`museStacks`/`remainMs` 帧上没有，写 `-`；`rep` 是**当前歌**的
    // 诗心，切歌后 Muse 层数与它无关（见 `WorldProbeLines.AppendMuse`）。
    private void EmitMuse(long now, in BardGauge bard, long? gcdDurationMs)
    {
        var builder = WorldProbeLines.Begin(_builder, "muse", now);
        WorldProbeLines.AppendMuse(builder, bard.Repertoire, null, null, gcdDurationMs, bard.ActiveSong.ToString(), bard.SongRemainingMs);
        Emit(builder);
    }

    // 联动行：量谱变化那一刻，把同帧的**多充能动作读数**和**目标身上的状态**一起写下来。
    //
    // 判读方式：某条多充能动作的 `剩余` 在诗心 +1 的同一帧掉了 7500ms（贤者的叙事谣下的碎心箭），
    // 而平时间隔的减少量只应等于两次量谱变化之间的 `dt`。`cd` 行也能看到跳变，但它是 1 秒采样，
    // 无法把跳变与"诗心那一层"对齐到同一时间戳——这一行的存在就是为了让因果关系可见。
    // 灵魂之声变化也走这一行（`soulDelta`/`soulSource`）：+5 跟判定还是跟 GCD，靠它分辨。
    private void EmitLink(in CombatFrame frame, long now, in BardGauge bard, int repertoireDelta, int soulDelta)
    {
        var builder = WorldProbeLines.Begin(_builder, "link", now);
        WorldProbeLines.Field(builder, "dt", _lastLinkMs == 0 ? 0 : now - _lastLinkMs);
        _lastLinkMs = now;
        WorldProbeLines.Field(builder, "song", bard.ActiveSong.ToString());
        WorldProbeLines.Field(builder, "songRemain", bard.SongRemainingMs);
        WorldProbeLines.Field(builder, "rep", bard.Repertoire);
        WorldProbeLines.Field(builder, "repDelta", repertoireDelta);
        WorldProbeLines.Field(builder, "soul", bard.SoulVoice);
        WorldProbeLines.AppendLinkSoul(
            builder,
            soulDelta,
            soulDelta == 0
                ? "-"
                : WorldProbeLines.SoulSource(
                    repertoireDelta > 0,
                    UsedSinceLastFrame() && _lastUsedKind == Contracts.ActionKind.Gcd));
        WorldProbeLines.AppendCharges(builder, frame.ActionStates.Span, 4);

        var targetId = frame.CurrentTarget.ObjectId ?? frame.Player.CurrentTargetObjectId ?? 0;
        if (targetId != 0)
            WorldProbeLines.AppendStatuses(builder, "target", frame.Statuses.Span, targetId, frame.Player.ObjectId, 8);

        var window = frame.ExecutionWindow;
        builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(WorldProbeLines.Invariant) ?? "-")
            .Append('/').Append(window.GcdDurationMs?.ToString(WorldProbeLines.Invariant) ?? "-")
            .Append(" | lock=").Append(TryRead(() => _actions.AnimationLock, out var animationLock)
                ? animationLock.ToString("F0", WorldProbeLines.Invariant)
                : "-");
        Emit(builder);
    }

    private void AccumulateFrameGap(long now)
    {
        if (_lastFrameMs <= 0)
            return;
        var gap = now - _lastFrameMs;
        if (gap <= 0)
            return;
        _intervalFrames++;
        _intervalGapSumMs += gap;
        if (gap > _intervalMaxGapMs)
            _intervalMaxGapMs = gap;
        if (gap > _sessionMaxGapMs)
            _sessionMaxGapMs = gap;
    }

    private void AppendActionFacts(StringBuilder builder, uint actualId, in ResolvedActionTarget target, in CombatFrame frame, ActionRangeCheck? knownRangeCheck, bool isItem)
    {
        if (isItem)
        {
            AppendItemFacts(builder, actualId);
        }
        else
        {
            AppendTri(builder, "unlocked", () => _actions.IsUnlocked(actualId));
            AppendTri(builder, "lvlOk", () => _actions.IsLevelEnough(actualId));
            AppendTri(builder, "ready", () => _actions.IsReady(actualId));
            AppendTri(builder, "offcd", () => _actions.IsActionOffCooldown(actualId));
            AppendTri(builder, "res", () => _actions.IsResourceSufficient(actualId));
            AppendFloat(builder, "cd", () => _actions.GetCooldownMs(actualId));
            AppendFloat(builder, "next", () => _actions.GetNextChargeMs(actualId));
            AppendFloat(builder, "dur", () => (float)_actions.GetRecastTime(actualId).TotalMilliseconds);

            var hasCharges = TryRead(() => _actions.CurrentCharges(actualId), out var current);
            var hasMaximum = TryRead(() => _actions.MaxCharges(actualId), out var maximum);
            if (hasCharges || hasMaximum)
            {
                builder.Append(" | chg=").Append(hasCharges ? current.ToString(WorldProbeLines.Invariant) : "-")
                    .Append('/').Append(hasMaximum ? maximum.ToString(WorldProbeLines.Invariant) : "-");
            }

            ushort? recastGroup = null;
            try
            {
                recastGroup = _actions.RecastGroup(actualId);
            }
            catch (Exception)
            {
                // 读不到就写 `-`：这个字段缺席不影响其余读数。
            }

            WorldProbeLines.Field(builder, "grp", recastGroup);
            AppendLong(builder, "cast", () => _actions.GetCastTimeMs(actualId));
            AppendFloat(builder, "range", () => _actions.GetActionRange(actualId));
            ActionRangeCheck? rangeCheck = knownRangeCheck;
            if (rangeCheck is null)
            {
                // lambda 不能捕获 `in` 形参，先拷贝一份值（结构体，拷贝无副作用）。
                var frozenTarget = target;
                if (TryRead(() => _actions.CheckActionRange(actualId, frozenTarget), out var readCheck))
                    rangeCheck = readCheck;
            }

            WorldProbeLines.Field(builder, "rangeCheck", rangeCheck?.ToString());
        }

        var window = frame.ExecutionWindow;
        builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(WorldProbeLines.Invariant) ?? "-")
            .Append('/').Append(window.GcdDurationMs?.ToString(WorldProbeLines.Invariant) ?? "-")
            .Append(" | cycle=").Append(window.GcdCycle)
            .Append(" | lock=").Append(TryRead(() => _actions.AnimationLock, out var animationLock)
                ? animationLock.ToString("F0", WorldProbeLines.Invariant)
                : "-");

        if (target.Kind == ResolvedActionTargetKind.Location)
        {
            WorldProbeLines.AppendLocationTarget(builder, target);
            return;
        }

        if (!WorldProbeLines.TryFindCombatant(frame, target.ObjectId, out var entity))
            return;
        if (entity.HitboxRadiusYalms is { } hitbox)
            builder.Append(" | hitbox=").Append(hitbox.ToString("F2", WorldProbeLines.Invariant));
        if (entity.PositionYalms is { } targetPosition && frame.Player.PositionYalms is { } playerPosition)
            WorldProbeLines.AppendGeometry(builder, playerPosition, frame.Player.FacingRadians, targetPosition, entity.FacingRadians);
    }

    // 道具/药水的读数走另一条路：`ReadItemState` 读背包与道具复唱，
    // 拿 `GetRecastTime`/`MaxCharges` 去问一个物品 id 只会得到另一套语义的 0。
    private void AppendItemFacts(StringBuilder builder, uint actualId)
    {
        if (!TryRead(() => _actions.ReadItemState(actualId), out var item))
        {
            WorldProbeLines.Field(builder, "owned", (bool?)null);
            return;
        }

        WorldProbeLines.Field(builder, "owned", item.Owned);
        WorldProbeLines.Field(builder, "itemActive", item.RecastActive);
        WorldProbeLines.Field(builder, "itemRemain", item.RecastRemainingMs);
        WorldProbeLines.Field(builder, "itemTotal", item.RecastTotalMs);
        WorldProbeLines.Field(builder, "itemElapsed", item.RecastElapsedMs);
    }

    private void Remember(in ActionIntent intent, uint actualId, long now)
    {
        _lastUsedId = actualId;
        _lastUsedKey = intent.ActionKey.Value;
        _lastUsedAtMs = now;
        _lastUsedKind = intent.Kind;
        if (_pending.Count == PendingCapacity)
            _pending.RemoveAt(0);
        _pending.Add(new PendingUse(actualId, intent.ActionKey.Value, now));
    }

    private PendingUse? TakePending(uint actionId)
    {
        for (var index = 0; index < _pending.Count; index++)
        {
            if (_pending[index].ActionId != actionId)
                continue;
            var pending = _pending[index];
            _pending.RemoveAt(index);
            return pending;
        }

        return null;
    }

    private void ExpirePending(long now)
    {
        for (var index = _pending.Count - 1; index >= 0; index--)
        {
            var pending = _pending[index];
            if (now - pending.AtMs < AcceptWindowMs)
                continue;
            _pending.RemoveAt(index);
            _misses++;
            var builder = WorldProbeLines.Begin(_builder, "miss", now);
            WorldProbeLines.Field(builder, "key", pending.Key);
            WorldProbeLines.Field(builder, "id", pending.ActionId);
            WorldProbeLines.Field(builder, "waitedMs", now - pending.AtMs);
            Emit(builder);
        }
    }

    private void Tally(in ActionIntent intent, uint actualId, in CombatFrame frame)
    {
        // 道具/药水的复唱在另一张表里，塞进动作汇总只会混进一个语义不同的 `dur`。
        if (intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion)
            return;

        if (!_tallies.TryGetValue(actualId, out var tally))
        {
            tally = new ActionTally { Key = intent.ActionKey.Value };
            _tallies[actualId] = tally;
        }

        tally.Count++;
        if (TryRead(() => (long)_actions.GetRecastTime(actualId).TotalMilliseconds, out var duration))
            tally.Duration = duration;
        if (TryRead(() => _actions.GetActionRange(actualId), out var range))
            tally.Range = range;
        if (TryRead(() => _actions.GetCastTimeMs(actualId), out var cast))
            tally.CastMs = cast;
        if (frame.ExecutionWindow.GcdRemainingMs is { } remaining)
        {
            if (remaining < tally.GcdMin)
                tally.GcdMin = remaining;
            if (remaining > tally.GcdMax)
                tally.GcdMax = remaining;
        }
    }

    private bool IsOccupied()
    {
        try
        {
            return _auras.IsPlayerOccupied();
        }
        catch (Exception exception)
        {
            ReportFault("occupancy", exception, _lastFrameMs);
            return false;
        }
    }

    private static bool? ParseEnvironmentOverride(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "0" or "false" or "off" or "no" => false,
        _ => true
    };

    private static void AppendTri(StringBuilder builder, string key, Func<bool> read)
    {
        if (TryRead(read, out var value))
            WorldProbeLines.Field(builder, key, value);
        else
            WorldProbeLines.Field(builder, key, (bool?)null);
    }

    private static void AppendFloat(StringBuilder builder, string key, Func<float> read)
    {
        if (TryRead(read, out var value))
            WorldProbeLines.Field(builder, key, value);
        else
            WorldProbeLines.Field(builder, key, (float?)null);
    }

    private static void AppendLong(StringBuilder builder, string key, Func<long> read)
    {
        if (TryRead(read, out var value))
            WorldProbeLines.Field(builder, key, value);
        else
            WorldProbeLines.Field(builder, key, (long?)null);
    }

    private static bool TryRead<T>(Func<T> read, out T value) where T : struct
    {
        try
        {
            value = read();
            return true;
        }
        catch (Exception)
        {
            value = default;
            return false;
        }
    }

    private void Emit(StringBuilder builder) => CoreLogger.Info(builder.ToString());

    private void ReportFault(string where, Exception exception, long nowMs)
    {
        var type = exception.GetType().Name;
        if (_faultOnce.ShouldLog(type.GetHashCode()))
            CoreLogger.Warning($"WORLD probe fault in {where}: {exception}");
        else if (_faultRepeat.ShouldLog(nowMs, 3_000))
            CoreLogger.Warning($"WORLD probe fault in {where}: still throwing {type}.");
    }

    // 一次已提交、还在等游戏确认的动作用来算 `lagMs` 与 `miss`。只存值，不存帧引用。
    private readonly record struct PendingUse(uint ActionId, string Key, long AtMs);

    // 会话汇总用：同一个动作在一场战斗里的读数范围。值都是原始读数，不含派生结论。
    private sealed class ActionTally
    {
        public string Key = string.Empty;
        public int Count;
        public long LockPeak;
        public long GcdMin = long.MaxValue;
        public long GcdMax = long.MinValue;
        public long Duration = -1;
        public float Range = -1;
        public long CastMs = -1;
    }
}
