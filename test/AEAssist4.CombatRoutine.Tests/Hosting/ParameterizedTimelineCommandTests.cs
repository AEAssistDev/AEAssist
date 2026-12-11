using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Timeline.Scripting;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// Phase 2 参数化时间轴命令执行与校验回归测试：
/// 1. 编译期受控 C# <see cref="ITimelineScript"/> 调用 0 参 / 1 参 / 多参 <c>InvokeCommand</c> 正常进入缓冲；
/// 2. <see cref="TimelineScriptHost"/> 按 <see cref="CommandSpec"/> 拒绝未知参数、缺失必填参数、类型错配与越界枚举值，
///    记录限流告警且不触发熔断器；
/// 3. 命名命令参数经 <see cref="CombatScheduler"/> → <see cref="PackageRotationProxy"/> → <see cref="INamedCommandContext"/>
///    完整传递到命令回调。
/// </summary>
public sealed class ParameterizedTimelineCommandTests
{
    private const string ParameterizedScriptSource = """
        using AEAssist4.CombatRoutine.Contracts;

        namespace TestParamScripts;

        public sealed class ParameterizedCommandScript : ITimelineScript
        {
            public void OnFightStart(ITimelineScriptContext context)
            {
                context.InvokeCommand("plain");
            }

            public void OnPhaseEnter(string phaseId, ITimelineScriptContext context)
            {
                context.InvokeCommand("single", "scope", TimelineValue.FromUtf8String("party"));
            }

            public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
            {
                if (frame.Encounter.CombatElapsedMs == 100)
                {
                    context.InvokeCommand(
                        "multi",
                        ("durationMs", TimelineValue.FromDurationMs(6000)),
                        ("force", TimelineValue.FromBool(true)));
                }
            }

            public void OnFightEnd(ITimelineScriptContext context) { }
        }
        """;

    [Fact]
    public void CompiledScriptBuffersZeroOneAndMultiArgumentCommands()
    {
        using var temp = new TemporaryDirectory();
        var scriptPath = Path.Combine(temp.Path, "ParamScript.cs");
        File.WriteAllText(scriptPath, ParameterizedScriptSource);

        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("ParamScript.cs", scriptPath, ParameterizedScriptSource)],
            Path.Combine(temp.Path, ".cache"));
        Assert.True(compile.Success, string.Join(" | ", compile.Diagnostics));
        Assert.NotNull(compile.Compiled);

        var specs = new Dictionary<string, CommandSpec>(StringComparer.Ordinal)
        {
            ["plain"] = new CommandSpec("Plain command"),
            ["single"] = new CommandSpec("Single arg command", Parameters:
            [
                new CommandParameterSpec("scope", TimelineValueKind.Utf8String, Required: true, AllowedValues: ["party", "self"])
            ]),
            ["multi"] = new CommandSpec("Multi arg command", Parameters:
            [
                new CommandParameterSpec("durationMs", TimelineValueKind.DurationMs, Required: true),
                new CommandParameterSpec("force", TimelineValueKind.Bool, Required: false),
            ]),
        };

        using var host = new TimelineScriptHost(
            compile.Compiled!,
            schedule: null,
            declaredVariables: new HashSet<string>(StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(["plain", "single", "multi"], StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal),
            commandSpecs: specs);

        var frame = MakeFrame(1000, 100);
        host.BeginFrame(in frame, new TimelinePhaseState("p1", 100, 0));
        host.OnFightStart();
        host.OnPhaseEnter("p1");
        host.OnFrame(in frame);
        host.EndFrame();

        Assert.False(host.IsTripped);
        Assert.Equal(["plain", "single", "multi"], host.PendingCommands);
        Assert.Equal(3, host.PendingCommandCalls.Count);

        Assert.Equal("plain", host.PendingCommandCalls[0].CommandName);
        Assert.Null(host.PendingCommandCalls[0].Arguments);

        Assert.Equal("single", host.PendingCommandCalls[1].CommandName);
        Assert.Equal("party", host.PendingCommandCalls[1].Arguments!["scope"].Utf8String);

        Assert.Equal("multi", host.PendingCommandCalls[2].CommandName);
        Assert.Equal(6000L, host.PendingCommandCalls[2].Arguments!["durationMs"].Int64);
        Assert.True(host.PendingCommandCalls[2].Arguments!["force"].Bool);

        host.ClearBufferedOutputs();
        Assert.Empty(host.PendingCommands);
        Assert.Empty(host.PendingCommandCalls);
    }

    [Fact]
    public void InvalidCommandArgumentsAreRejectedWithWarningWithoutTrippingCircuitBreaker()
    {
        var specs = new Dictionary<string, CommandSpec>(StringComparer.Ordinal)
        {
            ["strict"] = new CommandSpec("Strict command", Parameters:
            [
                new CommandParameterSpec("mode", TimelineValueKind.Utf8String, Required: true, AllowedValues: ["fast", "safe"]),
                new CommandParameterSpec("count", TimelineValueKind.Int64, Required: false),
            ]),
        };

        var warnings = new List<string>();
        var script = new InvalidCallsScript();
        using var host = new TimelineScriptHost(
            [script],
            schedule: null,
            declaredVariables: new HashSet<string>(StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(["strict"], StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal),
            logWarning: msg => warnings.Add(msg),
            commandSpecs: specs);

        var frame = MakeFrame(1000, 100);
        host.BeginFrame(in frame, new TimelinePhaseState("p1", 100, 0));
        host.OnFrame(in frame);
        host.EndFrame();

        Assert.False(host.IsTripped);
        // LogMaxTokens = 5.0：同帧 6 次非法调用应受限流器限制最多输出 5 条告警，且绝不触发熔断。
        Assert.Equal(5, warnings.Count);
        var accepted = Assert.Single(host.PendingCommandCalls);
        Assert.Equal("strict", accepted.CommandName);
        Assert.Equal("safe", accepted.Arguments!["mode"].Utf8String);
    }

    [Fact]
    public void CommandArgumentsPropagateThroughSchedulerAndProxyToNamedCommandContext()
    {
        var sessionKey = PackageSessionKey.Create("param-test");
        var registry = new PackageInvocationRegistry();
        registry.RegisterSession(sessionKey, () => { });

        IReadOnlyDictionary<string, TimelineValue>? capturedArgs = null;
        bool hasDuration = false;
        long capturedDuration = 0;
        bool hasMissing = true;

        NamedCommandCallback handler = (_, ctx) =>
        {
            capturedArgs = ctx.Arguments;
            hasDuration = ctx.TryGetArgument("durationMs", out var dv);
            capturedDuration = dv.Int64;
            hasMissing = ctx.TryGetArgument("absent", out TimelineValue _);
            return NamedCommandResult.Completed;
        };

        var rot = Contracts.Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .Command("suppress", handler, new CommandSpec("Suppress", Parameters:
            [
                new CommandParameterSpec("durationMs", TimelineValueKind.DurationMs, Required: true),
            ]))
            .Freeze();

        var identity = new RotationIdentity(new("pkg"), new("rot"));
        var metadata = new RotationMetadata(identity, "Rot", "Author", [JobId.Bard], 1, 100, "Combat", rot.Resolvers, rot.Plans, rot.Commands, rot.ActionCatalog);
        var callbacks = new PackageCallbackMap
        {
            Resolvers = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Commands = new Dictionary<string, CallbackId>(StringComparer.Ordinal)
            {
                ["suppress"] = registry.Register(sessionKey, PackageCallbackKind.NamedCommand, handler),
            },
            Plans = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
        };
        var proxy = new PackageRotationProxy(registry, sessionKey, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));
        var scheduler = new CombatScheduler();
        var frame = MakeFrame(1000, 100);
        scheduler.InstallPublication(proxy);

        var args = new Dictionary<string, TimelineValue>(StringComparer.Ordinal)
        {
            ["durationMs"] = TimelineValue.FromDurationMs(7500),
        };
        var result = scheduler.InvokeNamedCommand("suppress", frame, proxy, args);
        Assert.Equal(NamedCommandOutcome.Completed, result.Outcome);
        Assert.NotNull(capturedArgs);
        Assert.True(hasDuration);
        Assert.Equal(7500L, capturedDuration);
        Assert.False(hasMissing);

        // 无参数调用应得到共享只读空字典。
        var plainResult = scheduler.InvokeNamedCommand("suppress", frame, proxy);
        Assert.Equal(NamedCommandOutcome.Completed, plainResult.Outcome);
        Assert.NotNull(capturedArgs);
        Assert.Empty(capturedArgs!);
        Assert.False(hasDuration);
        Assert.False(hasMissing);
    }

    private static CombatFrame MakeFrame(long sampledAtMs, long elapsedMs) =>
        default(CombatFrame) with
        {
            Header = new CombatFrameHeader(sampledAtMs, 1, 1),
            Encounter = new EncounterSnapshot(true, elapsedMs, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
            Player = new PlayerSnapshot(1, JobId.Bard, 100, System.Numerics.Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000),
        };

    private sealed class InvalidCallsScript : ITimelineScript
    {
        public void OnFightStart(ITimelineScriptContext context) { }
        public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
        public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
        {
            // 1. 缺失必填参数 mode（0 参）。
            context.InvokeCommand("strict");
            // 2. 未知参数名。
            context.InvokeCommand("strict", "unknown", TimelineValue.FromBool(true));
            // 3. 类型不匹配（mode 需要 Utf8String，传 Int64）。
            context.InvokeCommand("strict", "mode", TimelineValue.FromInt64(1));
            // 4. AllowedValues 不包含的值。
            context.InvokeCommand("strict", "mode", TimelineValue.FromUtf8String("greedy"));
            // 5. 多参时缺失必填 mode（只传可选 count）。
            context.InvokeCommand("strict", ("count", TimelineValue.FromInt64(2)));
            // 6. 重复参数名。
            context.InvokeCommand("strict", ("mode", TimelineValue.FromUtf8String("fast")), ("mode", TimelineValue.FromUtf8String("safe")));
            // 7. 合法调用（应入队）。
            context.InvokeCommand("strict", ("mode", TimelineValue.FromUtf8String("safe")), ("count", TimelineValue.FromInt64(3)));
        }
        public void OnFightEnd(ITimelineScriptContext context) { }
    }
}
