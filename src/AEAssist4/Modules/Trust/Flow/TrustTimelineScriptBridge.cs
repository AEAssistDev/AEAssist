using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.Trust;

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

    private CompiledTimelineScript? _compiled;
    private TimelineCompiledEncounterPlan? _plan;
    private EncounterSensorHost? _sensorHost;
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

    /// <summary>当前是否已装载并激活扩展脚本。</summary>
    public bool IsScriptActive => !_disposed && !_bridgeTripped && _sensorHost is { IsActive: true };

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

    /// <summary>按单次副本 Run 代次复位全部脚本变量/标志/整数回默认值。</summary>
    public void SyncRun(long runGeneration) => _sensorHost?.SyncRun(runGeneration);

    /// <summary>
    /// 单帧执行全部匹配的扩展感知回调，并用 <see cref="IComputeClock"/> 执行 1.0ms 连续超时熔断守卫。
    /// </summary>
    public void UpdateFrame(in CombatFrame frame, string activePhaseId = "global")
    {
        if (!IsScriptActive || _sensorHost is null || _plan is null)
            return;

        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;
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
        _compiled?.Dispose();
        _compiled = null;
        _plan = null;
        _loadedScriptPath = null;
        _consecutiveSlowFrames = 0;
        _bridgeTripped = false;
        _bridgeTripReason = null;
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
