using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 宿主侧受控 C# 时间轴脚本运行时宿：
/// 负责驱动 <see cref="ITimelineScript"/> 生命周期与脚本条件/动作回调、
/// 以零堆分配方式缓冲与按白名单校验脚本输出、并实现异常（连续 3 次或初始化 1 次）与耗时（连续 5 帧 &gt; 1.0ms）熔断器。
/// 熔断后仅停用脚本扩展，声明式时间轴与 ACR 照常运行。
/// </summary>
[SuppressMessage("AEAssist4", "AEAS0008", Justification = "Measure script callback execution duration via Stopwatch.GetTimestamp for circuit breaker threshold (>1.0ms), not frame clock.")]
public sealed class TimelineScriptHost : IDisposable
{
    /// <summary>触发异常熔断的连续异常次数上限。</summary>
    public const int MaxConsecutiveExceptions = 3;

    /// <summary>单帧脚本回调总耗时告警/熔断阈值（毫秒）。</summary>
    public const double SlowFrameThresholdMs = 1.0;

    /// <summary>触发性能熔断的连续超时帧数上限。</summary>
    public const int MaxConsecutiveSlowFrames = 5;

    private const double LogMaxTokens = 5.0;
    private const double LogRefillPerMs = 1.0 / 1000.0;

    private CompiledTimelineScript? _compiled;
    private ITimelineScript[] _directScripts;
    private readonly ScriptContext _context;
    private readonly TimelineSchedule? _schedule;
    private readonly IReadOnlySet<string> _declaredVariables;
    private readonly IReadOnlySet<string> _mutationKeys;
    private readonly IReadOnlySet<string> _commandNames;
    private readonly IReadOnlyDictionary<string, CommandSpec>? _commandSpecs;
    private readonly IReadOnlySet<string> _hotkeyKeys;
    private readonly Action<string> _logInfo;
    private readonly Action<string> _logWarning;

    private readonly List<(string Name, TimelineValue Value)> _pendingVariables = [];
    private readonly List<string> _pendingMutations = [];
    private readonly List<string> _pendingCommands = [];
    private readonly List<TimelineScriptCommandCall> _pendingCommandCalls = [];
    private readonly List<Dictionary<string, TimelineValue>> _commandArgPool = [];
    private int _commandArgPoolUsed;
    private readonly List<string> _pendingHotkeys = [];
    private bool? _pendingBurstHold;

    private TimelinePhaseState _currentPhaseState;
    private IReadOnlyDictionary<string, TimelineValue>? _currentVariables;
    private ITimelineFactSource? _currentFacts;
    private long _currentSampledAtMs;
    private long _currentCombatElapsedMs;

    private double _infoLogTokens = LogMaxTokens;
    private long _lastInfoLogRefillMs = long.MinValue;
    private double _warnLogTokens = LogMaxTokens;
    private long _lastWarnLogRefillMs = long.MinValue;

    private int _consecutiveExceptions;
    private int _consecutiveSlowFrames;
    private long _currentFrameTicks;
    private bool _inFrame;
    private bool _inFight;
    private bool _tripped;
    private string? _tripReason;
    private bool _disposed;

    /// <summary>使用已编译且加载进可回收 ALC 的脚本集合构造宿主。</summary>
    public TimelineScriptHost(
        CompiledTimelineScript compiled,
        TimelineSchedule? schedule,
        IReadOnlySet<string> declaredVariables,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null,
        IReadOnlyDictionary<string, CommandSpec>? commandSpecs = null)
        : this(
            compiled ?? throw new ArgumentNullException(nameof(compiled)),
            [],
            schedule,
            declaredVariables,
            mutationKeys,
            commandNames,
            hotkeyKeys,
            logInfo,
            logWarning,
            commandSpecs)
    {
    }

    /// <summary>使用显式脚本实例或工厂（供隔离单元测试与初始化异常测试）构造宿主。</summary>
    public TimelineScriptHost(
        IReadOnlyList<ITimelineScript> scripts,
        TimelineSchedule? schedule,
        IReadOnlySet<string> declaredVariables,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null,
        IReadOnlyDictionary<string, CommandSpec>? commandSpecs = null)
        : this(
            null,
            scripts is null ? throw new ArgumentNullException(nameof(scripts)) : scripts.ToArray(),
            schedule,
            declaredVariables,
            mutationKeys,
            commandNames,
            hotkeyKeys,
            logInfo,
            logWarning,
            commandSpecs)
    {
    }

    private TimelineScriptHost(
        CompiledTimelineScript? compiled,
        ITimelineScript[] directScripts,
        TimelineSchedule? schedule,
        IReadOnlySet<string> declaredVariables,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        Action<string>? logInfo,
        Action<string>? logWarning,
        IReadOnlyDictionary<string, CommandSpec>? commandSpecs)
    {
        _compiled = compiled;
        _directScripts = directScripts;
        _schedule = schedule;
        _declaredVariables = declaredVariables ?? throw new ArgumentNullException(nameof(declaredVariables));
        _mutationKeys = mutationKeys ?? throw new ArgumentNullException(nameof(mutationKeys));
        _commandNames = commandNames ?? throw new ArgumentNullException(nameof(commandNames));
        _commandSpecs = commandSpecs;
        _hotkeyKeys = hotkeyKeys ?? throw new ArgumentNullException(nameof(hotkeyKeys));
        _logInfo = logInfo ?? CoreLogger.Info;
        _logWarning = logWarning ?? CoreLogger.Warning;
        _context = new ScriptContext(this);
    }

    /// <summary>使用工厂创建脚本实例；若构造阶段抛异常则立即触发熔断（1 次初始化异常即停用脚本）。</summary>
    public static TimelineScriptHost CreateWithInitializer(
        Func<ITimelineScript> factory,
        TimelineSchedule? schedule,
        IReadOnlySet<string> declaredVariables,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null,
        IReadOnlyDictionary<string, CommandSpec>? commandSpecs = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var warn = logWarning ?? CoreLogger.Warning;
        try
        {
            var script = factory();
            return new TimelineScriptHost([script], schedule, declaredVariables, mutationKeys, commandNames, hotkeyKeys, logInfo, warn, commandSpecs);
        }
        catch (Exception ex)
        {
            var host = new TimelineScriptHost([], schedule, declaredVariables, mutationKeys, commandNames, hotkeyKeys, logInfo, warn, commandSpecs);
            host.Trip($"initialization exception ({ex.GetType().Name}: {ex.Message})");
            return host;
        }
    }

    /// <summary>构造一个已处于熔断停用状态的宿主（例如脚本构造阶段异常回退）。</summary>
    public static TimelineScriptHost CreateTripped(
        string reason,
        TimelineSchedule? schedule,
        IReadOnlySet<string> declaredVariables,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        Action<string>? logInfo = null,
        Action<string>? logWarning = null,
        IReadOnlyDictionary<string, CommandSpec>? commandSpecs = null)
    {
        var host = new TimelineScriptHost([], schedule, declaredVariables, mutationKeys, commandNames, hotkeyKeys, logInfo, logWarning, commandSpecs);
        host.Trip(reason);
        return host;
    }

    /// <summary>脚本熔断器是否已跳闸停用。</summary>
    public bool IsTripped => _tripped;

    /// <summary>熔断跳闸原因（未跳闸时为 null）。</summary>
    public string? TripReason => _tripReason;

    /// <summary>脚本扩展当前是否仍处于可用状态。</summary>
    public bool IsActive => !_tripped && !_disposed && ScriptCount > 0;

    /// <summary>当前缓冲待写入的变量变更数。</summary>
    public IReadOnlyList<(string Name, TimelineValue Value)> PendingVariables => _pendingVariables;

    /// <summary>当前缓冲待执行的设置变更列表。</summary>
    public IReadOnlyList<string> PendingMutations => _pendingMutations;

    /// <summary>当前缓冲待调用的命名命令列表。</summary>
    public IReadOnlyList<string> PendingCommands => _pendingCommands;

    /// <summary>当前缓冲待调用的参数化命名命令列表。</summary>
    public IReadOnlyList<TimelineScriptCommandCall> PendingCommandCalls => _pendingCommandCalls;

    /// <summary>当前缓冲待触发的热键列表。</summary>
    public IReadOnlyList<string> PendingHotkeys => _pendingHotkeys;

    /// <summary>当前缓冲待更新的爆发暂缓标志（null 表示本帧未修改）。</summary>
    public bool? PendingBurstHold => _pendingBurstHold;

    private int ScriptCount => _compiled is not null ? _compiled.Scripts.Count : _directScripts.Length;

    private ITimelineScript GetScript(int index) =>
        _compiled is not null ? _compiled.Scripts[index] : _directScripts[index];

    /// <summary>开始一帧的脚本上下文与耗时计数。</summary>
    public void BeginFrame(
        in CombatFrame frame,
        TimelinePhaseState phaseState,
        IReadOnlyDictionary<string, TimelineValue>? variables = null,
        ITimelineFactSource? facts = null)
    {
        _currentPhaseState = phaseState;
        _currentVariables = variables;
        _currentFacts = facts;
        _currentSampledAtMs = frame.Header.SampledAtMs;
        _currentCombatElapsedMs = frame.Encounter.CombatElapsedMs ?? 0L;
        _currentFrameTicks = 0;
        _inFrame = true;
    }

    /// <summary>结束一帧的耗时统计并在连续超时达到阈值时熔断。</summary>
    public void EndFrame()
    {
        if (!_inFrame)
            return;
        _inFrame = false;
        EvaluateFrameDuration(_currentFrameTicks);
    }

    /// <summary>触发 <see cref="ITimelineScript.OnFightStart"/>。</summary>
    public void OnFightStart()
    {
        if (!IsActive)
            return;

        _inFight = true;
        var count = ScriptCount;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                return;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                script.OnFightStart(_context);
                _consecutiveExceptions = 0;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "OnFightStart", ex);
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }
    }

    /// <summary>触发 <see cref="ITimelineScript.OnPhaseEnter"/>。</summary>
    public void OnPhaseEnter(string phaseId)
    {
        if (!IsActive || string.IsNullOrEmpty(phaseId))
            return;

        var count = ScriptCount;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                return;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                script.OnPhaseEnter(phaseId, _context);
                _consecutiveExceptions = 0;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "OnPhaseEnter", ex);
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }
    }

    /// <summary>触发 <see cref="ITimelineScript.OnFrame"/>。</summary>
    public void OnFrame(in CombatFrame frame)
    {
        if (!IsActive)
            return;

        var standaloneFrame = !_inFrame;
        if (standaloneFrame)
        {
            _currentSampledAtMs = frame.Header.SampledAtMs;
            _currentCombatElapsedMs = frame.Encounter.CombatElapsedMs ?? 0L;
            _currentFrameTicks = 0;
        }

        var count = ScriptCount;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                break;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                script.OnFrame(in frame, _context);
                _consecutiveExceptions = 0;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "OnFrame", ex);
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        if (standaloneFrame && IsActive)
            EvaluateFrameDuration(_currentFrameTicks);
    }

    /// <summary>触发 <see cref="ITimelineScript.OnFightEnd"/>（仅在曾进入战斗时调用）。</summary>
    public void OnFightEnd()
    {
        if (!_inFight)
            return;
        _inFight = false;

        if (!IsActive)
            return;

        var count = ScriptCount;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                return;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                script.OnFightEnd(_context);
                _consecutiveExceptions = 0;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "OnFightEnd", ex);
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }
    }

    /// <summary>求值声明式时间轴中的脚本条件节点；未加载或已熔断时返回 <see cref="TimelineTruth.Unknown"/>。</summary>
    public TimelineTruth EvaluateCondition(string name, in CombatFrame frame)
    {
        if (!IsActive || string.IsNullOrWhiteSpace(name))
            return TimelineTruth.Unknown;

        var count = ScriptCount;
        var anyEvaluated = false;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                return TimelineTruth.Unknown;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                var result = script.EvaluateCondition(name, in frame, _context);
                _consecutiveExceptions = 0;
                anyEvaluated = true;
                if (result)
                    return TimelineTruth.True;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "EvaluateCondition", ex);
                return TimelineTruth.Unknown;
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        return anyEvaluated ? TimelineTruth.False : TimelineTruth.Unknown;
    }

    /// <summary>执行声明式时间轴中的脚本动作节点。</summary>
    public void ExecuteAction(string name, in CombatFrame frame)
    {
        if (!IsActive || string.IsNullOrWhiteSpace(name))
            return;

        var count = ScriptCount;
        for (var i = 0; i < count; i++)
        {
            if (!IsActive)
                return;
            var script = GetScript(i);
            var start = Stopwatch.GetTimestamp();
            try
            {
                script.ExecuteAction(name, in frame, _context);
                _consecutiveExceptions = 0;
            }
            catch (Exception ex)
            {
                HandleCallbackException(script, "ExecuteAction", ex);
            }
            finally
            {
                _currentFrameTicks += Stopwatch.GetTimestamp() - start;
            }
        }
    }

    /// <summary>清空本帧已消费的缓冲输出（不释放集合容量以保持零分配）。</summary>
    public void ClearBufferedOutputs()
    {
        _pendingVariables.Clear();
        _pendingMutations.Clear();
        _pendingCommands.Clear();
        _pendingCommandCalls.Clear();
        for (var i = 0; i < _commandArgPoolUsed; i++)
            _commandArgPool[i].Clear();
        _commandArgPoolUsed = 0;
        _pendingHotkeys.Clear();
        _pendingBurstHold = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        OnFightEnd();
        _disposed = true;
        ClearBufferedOutputs();
        _currentVariables = null;
        _currentFacts = null;

        Array.Clear(_directScripts);
        _directScripts = [];

        var compiled = _compiled;
        _compiled = null;
        compiled?.Dispose();
    }

    private void HandleCallbackException(ITimelineScript script, string methodName, Exception ex)
    {
        _consecutiveExceptions++;
        var scriptName = script.GetType().Name;
        _logWarning($"Timeline script '{scriptName}.{methodName}' threw {ex.GetType().Name}: {ex.Message}");
        if (_consecutiveExceptions >= MaxConsecutiveExceptions)
            Trip($"consecutive exceptions ({_consecutiveExceptions}) in '{scriptName}.{methodName}'");
    }

    private void EvaluateFrameDuration(long ticks)
    {
        if (_tripped || _disposed)
            return;

        var elapsedMs = ticks * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs > SlowFrameThresholdMs)
        {
            _consecutiveSlowFrames++;
            if (_consecutiveSlowFrames >= MaxConsecutiveSlowFrames)
                Trip($"frame duration {elapsedMs:F2}ms > {SlowFrameThresholdMs:F1}ms for {_consecutiveSlowFrames} consecutive frames");
        }
        else
        {
            _consecutiveSlowFrames = 0;
        }
    }

    private void Trip(string reason)
    {
        if (_tripped)
            return;
        _tripped = true;
        _tripReason = reason;
        ClearBufferedOutputs();
        _logWarning($"Timeline script circuit breaker tripped ({reason}); script disabled while declarative timeline continues.");
    }

    private void LogRateLimited(bool warning, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        var nowMs = _currentSampledAtMs;
        if (warning)
        {
            if (!TryConsumeToken(ref _warnLogTokens, ref _lastWarnLogRefillMs, nowMs))
                return;
            _logWarning($"[TimelineScript] {message}");
        }
        else
        {
            if (!TryConsumeToken(ref _infoLogTokens, ref _lastInfoLogRefillMs, nowMs))
                return;
            _logInfo($"[TimelineScript] {message}");
        }
    }

    private static bool TryConsumeToken(ref double tokens, ref long lastRefillMs, long nowMs)
    {
        if (lastRefillMs == long.MinValue)
        {
            lastRefillMs = nowMs;
            tokens = LogMaxTokens;
        }
        else if (nowMs > lastRefillMs)
        {
            tokens = Math.Min(LogMaxTokens, tokens + (nowMs - lastRefillMs) * LogRefillPerMs);
            lastRefillMs = nowMs;
        }

        if (tokens < 1.0)
            return false;

        tokens -= 1.0;
        return true;
    }

    private sealed class ScriptContext(TimelineScriptHost host) : ITimelineScriptContext
    {
        public TimelinePhaseState PhaseState => host._currentPhaseState;
        public TimelineSchedule? Schedule => host._schedule;
        public long CombatElapsedMs => host._currentCombatElapsedMs;

        public bool TryGetVariable(string name, out TimelineValue value)
        {
            if (host._currentVariables is not null && !string.IsNullOrEmpty(name))
                return host._currentVariables.TryGetValue(name, out value);
            value = default;
            return false;
        }

        public bool TryGetFact(string name, out TimelineValue value)
        {
            if (host._currentFacts is not null && !string.IsNullOrEmpty(name))
                return host._currentFacts.TryGetFact(name, out value);
            value = default;
            return false;
        }

        public void SetVariable(string name, TimelineValue value)
        {
            if (string.IsNullOrWhiteSpace(name) || !host._declaredVariables.Contains(name))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared variable write '{name}'.");
                return;
            }
            host._pendingVariables.Add((name, value));
        }

        public void ApplyMutation(string mutationKey)
        {
            if (string.IsNullOrWhiteSpace(mutationKey) || !host._mutationKeys.Contains(mutationKey))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared mutation '{mutationKey}'.");
                return;
            }
            host._pendingMutations.Add(mutationKey);
        }

        public void InvokeCommand(string commandName)
        {
            if (string.IsNullOrWhiteSpace(commandName) || !host._commandNames.Contains(commandName))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared command '{commandName}'.");
                return;
            }

            if (host._commandSpecs is not null && host._commandSpecs.TryGetValue(commandName, out var spec)
                && spec.Parameters is { Count: > 0 } parameters)
            {
                for (var i = 0; i < parameters.Count; i++)
                {
                    if (parameters[i].Required)
                    {
                        host.LogRateLimited(warning: true, $"Dropped command '{commandName}': missing required parameter '{parameters[i].Name}'.");
                        return;
                    }
                }
            }

            host._pendingCommands.Add(commandName);
            host._pendingCommandCalls.Add(new TimelineScriptCommandCall(commandName));
        }

        public void InvokeCommand(string commandName, string argName, TimelineValue argValue)
        {
            if (string.IsNullOrWhiteSpace(commandName) || !host._commandNames.Contains(commandName))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared command '{commandName}'.");
                return;
            }

            if (string.IsNullOrWhiteSpace(argName))
            {
                host.LogRateLimited(warning: true, $"Dropped command '{commandName}': blank argument name.");
                return;
            }

            if (host._commandSpecs is not null && host._commandSpecs.TryGetValue(commandName, out var spec))
            {
                if (!ValidateSingleArgument(commandName, spec, argName, argValue))
                    return;
            }

            var args = RentCommandArgMap(1);
            args[argName] = argValue;
            host._pendingCommands.Add(commandName);
            host._pendingCommandCalls.Add(new TimelineScriptCommandCall(commandName, args));
        }

        public void InvokeCommand(string commandName, params (string Name, TimelineValue Value)[] args)
        {
            if (args is null || args.Length == 0)
            {
                InvokeCommand(commandName);
                return;
            }

            if (string.IsNullOrWhiteSpace(commandName) || !host._commandNames.Contains(commandName))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared command '{commandName}'.");
                return;
            }

            var argMap = RentCommandArgMap(args.Length);
            for (var i = 0; i < args.Length; i++)
            {
                var (name, value) = args[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    ReleaseUnusedCommandArgMap(argMap);
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': blank argument name.");
                    return;
                }
                if (!argMap.TryAdd(name, value))
                {
                    ReleaseUnusedCommandArgMap(argMap);
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': duplicate argument '{name}'.");
                    return;
                }
            }

            if (host._commandSpecs is not null && host._commandSpecs.TryGetValue(commandName, out var spec))
            {
                if (!ValidateArgumentMap(commandName, spec, argMap))
                {
                    ReleaseUnusedCommandArgMap(argMap);
                    return;
                }
            }

            host._pendingCommands.Add(commandName);
            host._pendingCommandCalls.Add(new TimelineScriptCommandCall(commandName, argMap));
        }

        private Dictionary<string, TimelineValue> RentCommandArgMap(int minCapacity)
        {
            if (host._commandArgPoolUsed < host._commandArgPool.Count)
            {
                var reused = host._commandArgPool[host._commandArgPoolUsed++];
                reused.Clear();
                return reused;
            }

            var created = new Dictionary<string, TimelineValue>(minCapacity, StringComparer.Ordinal);
            host._commandArgPool.Add(created);
            host._commandArgPoolUsed++;
            return created;
        }

        private void ReleaseUnusedCommandArgMap(Dictionary<string, TimelineValue> map)
        {
            map.Clear();
            if (host._commandArgPoolUsed > 0 && ReferenceEquals(host._commandArgPool[host._commandArgPoolUsed - 1], map))
                host._commandArgPoolUsed--;
        }

        private bool ValidateSingleArgument(string commandName, CommandSpec spec, string argName, TimelineValue argValue)
        {
            var parameters = spec.Parameters;
            if (parameters is null || parameters.Count == 0)
            {
                host.LogRateLimited(warning: true, $"Dropped command '{commandName}': undeclared argument '{argName}'.");
                return false;
            }

            CommandParameterSpec? matched = null;
            for (var i = 0; i < parameters.Count; i++)
            {
                var p = parameters[i];
                if (string.Equals(p.Name, argName, StringComparison.Ordinal))
                {
                    matched = p;
                }
                else if (p.Required)
                {
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': missing required parameter '{p.Name}'.");
                    return false;
                }
            }

            if (matched is null)
            {
                host.LogRateLimited(warning: true, $"Dropped command '{commandName}': undeclared argument '{argName}'.");
                return false;
            }

            return ValidateParameterValue(commandName, matched, argValue);
        }

        private bool ValidateArgumentMap(string commandName, CommandSpec spec, Dictionary<string, TimelineValue> argMap)
        {
            var parameters = spec.Parameters;
            if (parameters is null || parameters.Count == 0)
            {
                host.LogRateLimited(warning: true, $"Dropped command '{commandName}': command accepts no arguments.");
                return false;
            }

            foreach (var kv in argMap)
            {
                var p = FindParameter(parameters, kv.Key);
                if (p is null)
                {
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': undeclared argument '{kv.Key}'.");
                    return false;
                }

                if (!ValidateParameterValue(commandName, p, kv.Value))
                    return false;
            }

            for (var i = 0; i < parameters.Count; i++)
            {
                var p = parameters[i];
                if (p.Required && !argMap.ContainsKey(p.Name))
                {
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': missing required parameter '{p.Name}'.");
                    return false;
                }
            }

            return true;
        }

        private bool ValidateParameterValue(string commandName, CommandParameterSpec parameter, TimelineValue value)
        {
            if (value.Kind != parameter.Kind)
            {
                host.LogRateLimited(warning: true, $"Dropped command '{commandName}': argument '{parameter.Name}' expected {parameter.Kind} but got {value.Kind}.");
                return false;
            }

            if (parameter.AllowedValues is { Count: > 0 } allowed && value.Kind == TimelineValueKind.Utf8String)
            {
                var text = value.Utf8String;
                var found = false;
                if (text is not null)
                {
                    for (var i = 0; i < allowed.Count; i++)
                    {
                        if (string.Equals(allowed[i], text, StringComparison.Ordinal))
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (!found)
                {
                    host.LogRateLimited(warning: true, $"Dropped command '{commandName}': argument '{parameter.Name}' value '{text}' is not in AllowedValues.");
                    return false;
                }
            }

            return true;
        }

        private static CommandParameterSpec? FindParameter(IReadOnlyList<CommandParameterSpec> parameters, string name)
        {
            for (var i = 0; i < parameters.Count; i++)
            {
                if (string.Equals(parameters[i].Name, name, StringComparison.Ordinal))
                    return parameters[i];
            }
            return null;
        }

        public void InvokeHotkey(string hotkeyKey)
        {
            if (string.IsNullOrWhiteSpace(hotkeyKey) || !host._hotkeyKeys.Contains(hotkeyKey))
            {
                host.LogRateLimited(warning: true, $"Dropped undeclared hotkey '{hotkeyKey}'.");
                return;
            }
            host._pendingHotkeys.Add(hotkeyKey);
        }

        public void SetBurstHold(bool hold) => host._pendingBurstHold = hold;

        public void LogInfo(string message) => host.LogRateLimited(warning: false, message);

        public void LogWarning(string message) => host.LogRateLimited(warning: true, message);
    }
}
