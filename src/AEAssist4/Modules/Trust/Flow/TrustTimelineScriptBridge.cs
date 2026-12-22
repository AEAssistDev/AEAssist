using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.Trust;

/// <summary>
/// 极窄零分配绝本剧本原语写入契约（供外部预编译 <c>.cs</c> 副本脚本直接提交 8 类正交原语）。
/// 副本脚本仅允许执行 <c>ActionId / StatusId / Headmarker / MapEffect → 8 类原语</c> 的薄映射，
/// 严禁在脚本内手写寻路、几何避险或疾跑调度逻辑。
/// </summary>
public interface ITrustChoreographySink
{
    /// <summary>清空当前帧原语缓冲计数（不释放预分配数组，0 B 分配）。</summary>
    void Clear();

    /// <summary>提交原语 1：8 人槽位分配 / 符号配对 / 拓扑防交叉规则。</summary>
    bool SubmitSlotAssignment(in SlotAssignmentRule rule);

    /// <summary>提交原语 2：<c>Player ↔ Clone</c> 实体映射与分身演出延迟回放规则。</summary>
    bool SubmitCloneProjection(in CloneProjectionRule rule);

    /// <summary>提交原语 3：短 / 中 / 长倒计时 Debuff 与多轮传染状态机展开规则。</summary>
    bool SubmitDebuffWave(in DebuffWaveExpander rule);

    /// <summary>提交原语 4：双边连线距离带、极值引导或友方水晶 Minkowski 禁区约束。</summary>
    bool SubmitCoupledBand(in CoupledBandConstraint constraint);

    /// <summary>提交原语 5：回返时空锚点与定身前朝向锁定约束。</summary>
    bool SubmitTemporalAnchor(in TemporalAnchorConstraint constraint);

    /// <summary>提交原语 6：多波步进穿尾与实测 <c>ActionEffect</c> 即时解封规约。</summary>
    bool SubmitTrailingWave(in TrailingWaveSpec spec);

    /// <summary>提交原语 7：静止 / 移动 / 凝视 / 击退+强制移动复合运动学覆写。</summary>
    bool SubmitKinematicsOverride(in KinematicsOverrideSpec spec);

    /// <summary>提交原语 8：强制或软疾跑时间窗声明。</summary>
    bool SubmitSprintWindow(in SprintWindowDeclaration declaration);

    /// <summary>更新未揭晓或已揭晓的条件分支状态（<c>resolvedBranchId == 0</c> 表示未揭晓保持多分支）。</summary>
    void SetBranchState(byte activeBranchMask, byte resolvedBranchId = 0);

    /// <summary>上报指定穿尾规则的某波次已收到实测 <c>ActionEffect</c>，立即按实测时刻解封。</summary>
    bool ConfirmTrailingWaveActionEffect(uint ruleId, byte waveIndex, float confirmedAtSec);
}

/// <summary>
/// 外部预编译副本脚本可选实现的剧本原语发射契约（受 <see cref="TrustTimelineScriptBridge"/> 1.0ms 熔断保护）。
/// </summary>
public interface ITrustChoreographyScript
{
    /// <summary>单帧根据最新战斗快照向 <paramref name="sink"/> 发射 8 类正交原语（要求热路径零堆分配）。</summary>
    void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink);
}

/// <summary>独立副本脚本预编译与加载结果摘要。</summary>
public readonly record struct TrustScriptPrecompileResult(
    bool Succeeded,
    bool HasScript,
    bool FromCache,
    string? ScriptPath,
    string? ErrorMessage);

/// <summary>
/// Trust 副本扩展脚本桥接器：
/// 复用宿主现有 <c>AEAssist4.Timeline.Scripting</c>（<see cref="TimelineScriptCompiler"/> +
/// <see cref="TimelineEncounterPlanExtractor"/> + <see cref="EncounterSensorHost"/>），
/// 强制要求仅引用独立 <c>.cs</c> 文件并在<b>进本前完成预编译</b>（杜绝首轮机制漏触发与 JSON 内联源码腐化），
/// 并在运行期叠加 <see cref="IComputeClock"/> 1.0ms 耗时熔断与可回收 ALC 完整释放。
/// </summary>
public sealed class TrustTimelineScriptBridge : IDisposable
{
    /// <summary>单帧脚本感知回调耗时熔断阈值（1000 微秒 = 1.0ms）。</summary>
    public const long SlowFrameBudgetMicroseconds = 1000L;

    /// <summary>触发耗时熔断的连续超时帧数上限。</summary>
    public const int MaxConsecutiveSlowFrames = 5;

    private readonly IComputeClock? _computeClock;
    private readonly Action<string>? _logInfo;
    private readonly Action<string>? _logWarning;
    private readonly ChoreographySubmissionBuffer _defaultChoreographyBuffer = new();

    private CompiledTimelineScript? _compiled;
    private TimelineCompiledEncounterPlan? _plan;
    private EncounterSensorHost? _sensorHost;
    private ITrustChoreographyScript? _choreographyScript;
    private ITrustChoreographySink? _externalChoreographySink;
    private string? _loadedScriptPath;
    private int _consecutiveSlowFrames;
    private bool _bridgeTripped;
    private string? _bridgeTripReason;
    private bool _disposed;

    /// <summary>构造副本扩展脚本桥接器。</summary>
    public TrustTimelineScriptBridge(
        IComputeClock? computeClock = null,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null)
    {
        _computeClock = computeClock;
        _logInfo = logInfo;
        _logWarning = logWarning;
    }

    /// <summary>内置预分配的 8 类剧本原语提交缓冲（热路径 0 B 分配）。</summary>
    public ChoreographySubmissionBuffer ChoreographyBuffer => _defaultChoreographyBuffer;

    /// <summary>当前生效的零分配剧本原语写入入口（外部未绑定时默认使用 <see cref="ChoreographyBuffer"/>）。</summary>
    public ITrustChoreographySink ChoreographySink => _externalChoreographySink ?? _defaultChoreographyBuffer;

    /// <summary>当前是否已装载并激活扩展脚本（感知脚本或绝本原语发射脚本）。</summary>
    public bool IsScriptActive => !_disposed && !_bridgeTripped && (_sensorHost is { IsActive: true } || _choreographyScript is not null);

    /// <summary>当前脚本或桥接器是否已触发熔断。</summary>
    public bool IsTripped => _bridgeTripped || (_sensorHost?.IsTripped ?? false);

    /// <summary>熔断原因说明；未熔断时为 null。</summary>
    public string? TripReason => _bridgeTripReason ?? _sensorHost?.TripReason;

    /// <summary>当前已预编译加载的独立脚本相对路径。</summary>
    public string? LoadedScriptPath => _loadedScriptPath;

    /// <summary>
    /// 进本前同步预编译并实例化副本清单引用的独立 <c>.cs</c> 扩展脚本（拒绝内联代码与路径穿越）。
    /// </summary>
    public TrustScriptPrecompileResult PrecompileForManifest(
        DungeonManifest manifest,
        string scriptRootDirectory,
        string cacheDirectory,
        string? coreAssemblyDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnloadCurrent();

        if (string.IsNullOrWhiteSpace(manifest.ScriptPath))
            return new TrustScriptPrecompileResult(true, HasScript: false, FromCache: false, null, null);

        if (manifest.HasDisallowedInlineScript())
        {
            return new TrustScriptPrecompileResult(
                Succeeded: false,
                HasScript: true,
                FromCache: false,
                manifest.ScriptPath,
                "Disallowed inline C# script or invalid relative .cs path.");
        }

        if (string.IsNullOrWhiteSpace(scriptRootDirectory) || string.IsNullOrWhiteSpace(cacheDirectory))
        {
            return new TrustScriptPrecompileResult(
                Succeeded: false,
                HasScript: true,
                FromCache: false,
                manifest.ScriptPath,
                "Script root directory and cache directory are required.");
        }

        var fullRoot = Path.GetFullPath(scriptRootDirectory);
        var fullScriptPath = Path.GetFullPath(Path.Combine(fullRoot, manifest.ScriptPath));
        if (!fullScriptPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return new TrustScriptPrecompileResult(
                Succeeded: false,
                HasScript: true,
                FromCache: false,
                manifest.ScriptPath,
                "Script path escapes script root directory.");
        }

        if (!File.Exists(fullScriptPath))
        {
            return new TrustScriptPrecompileResult(
                Succeeded: false,
                HasScript: true,
                FromCache: false,
                manifest.ScriptPath,
                $"Script file not found: {manifest.ScriptPath}");
        }

        var sourceText = File.ReadAllText(fullScriptPath);
        var sources = new[] { new TimelineScriptSource(manifest.ScriptPath, fullScriptPath, sourceText) };

        var compileResult = TimelineScriptCompiler.CompileOrLoadFromCache(
            sources,
            cacheDirectory,
            TimelineScriptKind.Encounter,
            coreAssemblyDirectory);

        if (!compileResult.Success || compileResult.Compiled is null)
        {
            var err = compileResult.Diagnostics.Count > 0
                ? compileResult.Diagnostics[0].ToString()
                : "Script compilation failed.";
            return new TrustScriptPrecompileResult(false, HasScript: true, FromCache: false, manifest.ScriptPath, err);
        }

        var extraction = TimelineEncounterPlanExtractor.Extract(compileResult.Compiled, schedule: null);
        if (!extraction.Success || extraction.Plan is null)
        {
            compileResult.Compiled.Dispose();
            var err = extraction.Diagnostics.Count > 0
                ? extraction.Diagnostics[0].Message
                : "Encounter script plan extraction failed.";
            return new TrustScriptPrecompileResult(false, HasScript: true, FromCache: compileResult.FromCache, manifest.ScriptPath, err);
        }

        _compiled = compileResult.Compiled;
        _plan = extraction.Plan;
        _sensorHost = new EncounterSensorHost(_compiled, _plan, schedule: null, _logInfo, _logWarning);
        _choreographyScript = DiscoverChoreographyScript(_compiled);
        _loadedScriptPath = manifest.ScriptPath;
        _consecutiveSlowFrames = 0;
        _bridgeTripped = false;
        _bridgeTripReason = null;

        return new TrustScriptPrecompileResult(
            Succeeded: true,
            HasScript: true,
            FromCache: compileResult.FromCache,
            manifest.ScriptPath,
            ErrorMessage: null);
    }

    /// <summary>
    /// 供无头单元测试或内存扩展使用：直接绑定预构建的 <see cref="TimelineCompiledEncounterPlan"/>。
    /// </summary>
    internal void BindDirectPlan(TimelineCompiledEncounterPlan plan, string scriptLabel = "direct-script.cs")
    {
        ArgumentNullException.ThrowIfNull(plan);
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnloadCurrent();
        _plan = plan;
        _sensorHost = new EncounterSensorHost(plan, schedule: null, _logInfo, _logWarning);
        _loadedScriptPath = scriptLabel;
        _consecutiveSlowFrames = 0;
        _bridgeTripped = false;
        _bridgeTripReason = null;
    }

    /// <summary>绑定自定义外部 <see cref="ITrustChoreographySink"/>（传 null 恢复默认预分配缓冲）。</summary>
    public void BindChoreographySink(ITrustChoreographySink? sink)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _externalChoreographySink = sink;
    }

    /// <summary>直接绑定内存中的绝本剧本原语发射器（供薄脚本扩展或无头单测使用，仍受 1.0ms 熔断保护）。</summary>
    public void BindChoreographyScript(ITrustChoreographyScript? script, string? scriptLabel = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _choreographyScript = script;
        if (!string.IsNullOrWhiteSpace(scriptLabel))
            _loadedScriptPath = scriptLabel;
        _consecutiveSlowFrames = 0;
        _bridgeTripped = false;
        _bridgeTripReason = null;
    }

    /// <summary>按单次副本 Run 代次复位全部脚本变量/标志/整数与剧本原语缓冲回默认值。</summary>
    public void SyncRun(long runGeneration)
    {
        _sensorHost?.SyncRun(runGeneration);
        ChoreographySink.Clear();
    }

    /// <summary>
    /// 单帧执行全部匹配的扩展感知回调与绝本原语发射器，并用 <see cref="IComputeClock"/> 执行 1.0ms 连续超时熔断守卫。
    /// </summary>
    public void UpdateFrame(in CombatFrame frame, string activePhaseId = "global")
    {
        if (!IsScriptActive)
            return;

        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;

        if (_sensorHost is { IsActive: true } && _plan is not null)
        {
            var phaseState = new TimelinePhaseState(activePhaseId, frame.Encounter.CombatElapsedMs ?? 0L, 1);
            _sensorHost.BeginFrame(in frame, phaseState);

            try
            {
                var sensors = _plan.Sensors;
                for (var i = 0; i < sensors.Count && _sensorHost.IsActive; i++)
                {
                    var sensor = sensors[i];
                    if (sensor.PhaseId != "*" && !string.Equals(sensor.PhaseId, activePhaseId, StringComparison.Ordinal))
                        continue;

                    if (sensor.ActionKind == TimelineEncounterSensorActionKind.Observe && sensor.ObserveCallback is not null)
                        _sensorHost.InvokeObserve(sensor.ObserveCallback, in frame);
                }
            }
            finally
            {
                _sensorHost.EndFrame();
            }
        }

        if (_choreographyScript is not null && !_bridgeTripped)
        {
            var sink = ChoreographySink;
            sink.Clear();
            _choreographyScript.EmitChoreography(in frame, activePhaseId, sink);
        }

        if (_computeClock is not null)
        {
            var elapsedUs = _computeClock.ElapsedMicroseconds - startUs;
            if (elapsedUs > SlowFrameBudgetMicroseconds)
            {
                _consecutiveSlowFrames++;
                if (_consecutiveSlowFrames >= MaxConsecutiveSlowFrames)
                {
                    _bridgeTripped = true;
                    _bridgeTripReason = $"Trust script bridge exceeded 1.0ms budget for {_consecutiveSlowFrames} consecutive frames ({elapsedUs}us).";
                    _logWarning?.Invoke(_bridgeTripReason);
                }
            }
            else
            {
                _consecutiveSlowFrames = 0;
            }
        }
    }

    /// <summary>读取扩展脚本产出的受控变量值（例如溶洞珊瑚颜色变量）。</summary>
    public bool TryGetVariable(string name, out TimelineValue value)
    {
        if (_sensorHost is not null && _sensorHost.Variables.TryGetValue(name, out value))
            return true;

        value = default;
        return false;
    }

    /// <summary>卸载当前已编译脚本并回收其 <see cref="TimelineScriptLoadContext"/>。</summary>
    public void UnloadCurrent()
    {
        _sensorHost?.Dispose();
        _sensorHost = null;
        _choreographyScript = null;
        _compiled?.Dispose();
        _compiled = null;
        _plan = null;
        _loadedScriptPath = null;
        _defaultChoreographyBuffer.Clear();
        _consecutiveSlowFrames = 0;
        _bridgeTripped = false;
        _bridgeTripReason = null;
    }

    private static ITrustChoreographyScript? DiscoverChoreographyScript(CompiledTimelineScript compiled)
    {
        var encounterScripts = compiled.EncounterScripts;
        for (var i = 0; i < encounterScripts.Count; i++)
        {
            if (encounterScripts[i] is ITrustChoreographyScript choreographyScript)
                return choreographyScript;
        }

        return null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        UnloadCurrent();
    }
}
