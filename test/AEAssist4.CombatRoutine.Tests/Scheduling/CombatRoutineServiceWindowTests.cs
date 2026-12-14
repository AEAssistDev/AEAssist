using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Xunit;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 提交窗口裁决统一收口于 `ExecutionWindowGates.Allows`：
// `CombatRoutineService.ValidateLive` 不再按策略上限二次拦截允许物理三插的计划步骤。
public sealed class CombatRoutineServiceWindowTests
{
    [Fact]
    public void TheHostAllowsNativeQueueReadinessOnlyForObjectTargetedGcds()
    {
        var queueChecks = new List<(uint ActionId, float RemainingMs, ulong TargetId)>();
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) =>
        {
            switch (method.Name)
            {
                case nameof(IMemApiAction.IsUnlocked):
                case nameof(IMemApiAction.IsLevelEnough):
                    return true;
                case nameof(IMemApiAction.GetCooldownMs):
                    return 430f;
                case nameof(IMemApiAction.CanQueueGcd):
                    queueChecks.Add(((uint)args![0]!, (float)args[1]!, (ulong)args[2]!));
                    return true;
                default:
                    return DispatchProxyStub.Default(method.ReturnType);
            }
        });
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA, action: actions);
        IActionExecutionHost host = fixture.Service;
        var ogcd = CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot);
        var gcd = ogcd with { Kind = ContractActionKind.Gcd, Lane = ActionLane.Gcd };
        var target = ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot);
        const uint actionId = CombatRoutineServiceFixture.ActualActionId;

        Assert.Equal(ContractErrorCode.None, host.ValidateLive(gcd, actionId, target));
        Assert.Equal(ContractErrorCode.ActionUnavailable, host.ValidateLive(ogcd, actionId, target));
        Assert.Equal(ContractErrorCode.ActionUnavailable, host.ValidateLive(gcd, actionId, ResolvedActionTarget.ForLocation(default)));
        Assert.Equal((actionId, 430f, CombatRoutineServiceFixture.Slot), Assert.Single(queueChecks));
    }

    [Fact]
    public void TheHostDoesNotSecondGuessTheGateOnAPlanStepsThirdWeave()
    {
        var intent = CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot);

        // 真实形状：本周期已经确认两插、没有在途，物理上还剩第三插的余量，策略上限是 2。
        // 字段顺序与 `ExecutionWindow` 的主构造器一致，逐项注明，改契约时这里会编译不过。
        var window = new ExecutionWindow(
            GcdCycle: 0,
            GcdDurationMs: 2_500,
            GcdRemainingMs: 2_000,
            GcdQueueOpenMs: 0,
            AnimationLockRemainingMs: 0,
            EstimatedLatencyMs: 80,
            SafetyMarginMs: 100,
            WeaveLockBudgetMs: 600,
            WeavesThatFit: 3,
            AllowedWeaves: 2,
            ConfirmedWeaveCount: 2,
            SubmittedWeaveReservations: 0,
            SubmittedReservations: 0,
            RemainingWeaveCapacity: 0,
            CanSubmitGcd: true,
            OgcdQueueOpen: true,
            CanSubmitOgcd: false,
            SecondHalfOpen: false,
            ClosedForCycle: false);

        // 提交门：计划步骤按物理上限放行，常规决策按策略上限关着。
        Assert.True(ExecutionWindowGates.Allows(intent, window, planStep: true));
        Assert.False(ExecutionWindowGates.Allows(intent, window));

        // 宿主侧的 live 校验不许再判一次窗口：它已经由上面那个函数回答过了，
        // 再判一次就等于让同一个事实有两个互相矛盾的答案。
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA);
        Assert.Equal(ContractErrorCode.None, ((IActionExecutionHost)fixture.Service).ValidateLive(intent, CombatRoutineServiceFixture.ActualActionId, ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot)));
    }

    [Fact]
    public void ForceCancelCastCancelsActiveCastWithCooldownAndSkipsWhenIdlePausedOrOutsideDuty()
    {
        var world = new SimulatedCombatWorld();
        var castingActionId = 100u;
        var cancelCalls = new List<ulong>();
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) => method.Name switch
        {
            nameof(IMemApiAction.CurrentCastingActionId) => castingActionId,
            nameof(IMemApiAction.TryCancelCast) => RecordCancel((ulong)args![0]!),
            nameof(IMemApiAction.GetRemainingGCDMs) => 0f,
            nameof(IMemApiAction.GetGCDDurationMs) => 2_500f,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });

        var forceCancelMechanic = false;
        var forceCancelAi = false;
        var plugins = CreateBmrPlugins(() => forceCancelMechanic, () => forceCancelAi, () => 0, () => float.MaxValue);
        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var auras = CombatRoutineServiceStubs.Aura();
        using var service = new CombatRoutineService(
            actions, auras, CombatRoutineServiceStubs.Client(), world, config, plugins,
            new EncounterTimelineLoader(), null, new WorldProbe(config, actions, auras));
        service.IsEnabled = true;

        var dispatcher = new RecordingDispatcher();
        var hotkeys = CreateHotkeys(dispatcher);
        var timeline = new TimelineInterpreter();

        // 无强断提示时不取消。
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Empty(cancelCalls);

        // 机制强断触发：立即取消，200ms 冷却期内不重复触发，满 200ms 仍未断完则重试。
        forceCancelMechanic = true;
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal([world.ReadPlayer()!.Value.ObjectId], cancelCalls);

        world.Advance(150);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Single(cancelCalls);

        world.Advance(50);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, cancelCalls.Count);

        // 读条结束（CurrentCastingActionId == 0）后重置冷却，下次新读条立刻取消。
        castingActionId = 0;
        world.Advance(10);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, cancelCalls.Count);

        castingActionId = 200u;
        forceCancelMechanic = false;
        forceCancelAi = true;
        world.Advance(10);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(3, cancelCalls.Count);

        // 暂停或不在副本进行中时不触发取消。
        service.IsPaused = true;
        world.Advance(300);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(3, cancelCalls.Count);

        service.IsPaused = false;
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { DutyState = DutyState.None });
        world.Advance(300);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(3, cancelCalls.Count);

        bool RecordCancel(ulong playerId)
        {
            cancelCalls.Add(playerId);
            return true;
        }
    }

    [Fact]
    public void BossModPyreticSuppressesActionsDisablesAutoAttackAndResumesCleanly()
    {
        var world = new SimulatedCombatWorld();
        var castingActionId = 100u;
        var suppressCalls = new List<ulong>();
        var cancelCalls = new List<ulong>();
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) => method.Name switch
        {
            nameof(IMemApiAction.CurrentCastingActionId) => castingActionId,
            nameof(IMemApiAction.SuppressCombatActions) => RecordVoid(suppressCalls, (ulong)args![0]!),
            nameof(IMemApiAction.TryCancelCast) => RecordCancel((ulong)args![0]!),
            nameof(IMemApiAction.GetRemainingGCDMs) => 0f,
            nameof(IMemApiAction.GetGCDDurationMs) => 2_500f,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });

        var forceCancelMechanic = false;
        var specialModeType = 1;
        var specialModeIn = 3.0f;
        var plugins = CreateBmrPlugins(() => forceCancelMechanic, () => false, () => specialModeType, () => specialModeIn);
        var config = new Configuration { Probe = new ProbeSettings { Enabled = false } };
        var auras = CombatRoutineServiceStubs.Aura();
        using var service = new CombatRoutineService(
            actions, auras, CombatRoutineServiceStubs.Client(), world, config, plugins,
            new EncounterTimelineLoader(), null, new WorldProbe(config, actions, auras));
        service.IsEnabled = true;

        var dispatcher = new RecordingDispatcher();
        var hotkeys = CreateHotkeys(dispatcher);
        var timeline = new TimelineInterpreter();
        var playerId = world.ReadPlayer()!.Value.ObjectId;

        // 距离热病大于 1.0s 时不压制。
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Empty(suppressCalls);
        Assert.False(service.Snapshot.HostState.ActionsSuppressed);
        Assert.False(service.Snapshot.HostState.SuppressActions);

        // 进入 1.0s 前置窗且同时收到 ForceCancelCastMechanic 时，仅走 SuppressCombatActions，不重复调 TryCancelCast，且不改动用户手动 IsPaused。
        specialModeIn = 0.8f;
        forceCancelMechanic = true;
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal([playerId], suppressCalls);
        Assert.Empty(cancelCalls);
        Assert.True(service.Snapshot.HostState.ActionsSuppressed);
        Assert.True(service.Snapshot.HostState.SuppressActions);
        Assert.False(service.IsPaused);

        // 机制已生效（<= 0）期间持续压制。
        specialModeIn = -0.5f;
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, suppressCalls.Count);
        Assert.Empty(cancelCalls);
        Assert.True(service.Snapshot.HostState.ActionsSuppressed);

        // 机制结束后自动恢复。
        specialModeType = 0;
        specialModeIn = float.MaxValue;
        forceCancelMechanic = false;
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, suppressCalls.Count);
        Assert.False(service.Snapshot.HostState.ActionsSuppressed);
        Assert.False(service.Snapshot.HostState.SuppressActions);

        // 手动暂停或不在副本进行中时不再调用 SuppressCombatActions。
        specialModeType = 1;
        specialModeIn = 0.3f;
        service.IsPaused = true;
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, suppressCalls.Count);

        service.IsPaused = false;
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { DutyState = DutyState.None });
        world.Advance(100);
        service.ProcessFrame(hotkeys, timeline, dispatcher);
        Assert.Equal(2, suppressCalls.Count);

        static object? RecordVoid(List<ulong> list, ulong id) { list.Add(id); return null; }
        bool RecordCancel(ulong id) { cancelCalls.Add(id); return true; }
    }

    [Theory]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 2.0f, true, 0u, 0L, true)]
    [InlineData(JobId.Monk, JobRole.MeleeDps, 7548u, 2.0f, true, 0u, 0L, true)]
    [InlineData(JobId.Bard, JobRole.RangedDps, 7548u, 2.0f, true, 0u, 0L, true)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 7559u, 2.0f, true, 0u, 0L, true)]
    [InlineData(JobId.BlackMage, JobRole.MagicDps, 7559u, 2.0f, true, 0u, 0L, true)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 2.0f, false, 0u, 0L, false)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 0.5f, true, 0u, 0L, false)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 3.5f, true, 0u, 0L, false)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 2.0f, true, 1209u, 4_000L, false)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 2.0f, true, 2663u, 4_000L, false)]
    [InlineData(JobId.WhiteMage, JobRole.Healer, 7559u, 2.0f, true, 160u, 4_000L, false)]
    [InlineData(JobId.Warrior, JobRole.Tank, 7548u, 2.0f, true, 1209u, 1_500L, true)]
    public void BossModKnockbackUsesRoleAntiKnockbackWhenEnabledAndNotAlreadyImmune(
        JobId job, JobRole role, uint expectedActionId, float knockbackInSeconds,
        bool autoAntiKnockback, uint activeStatusId, long statusRemainingMs, bool expected)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { Job = job, Role = role, Level = 100 });
        Assert.True(world.TryReadLiveEntity(world.Player.ObjectId, out var player));
        world.SetEntities([new(player, "Player")]);
        world.SetCurrentTarget(null);
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with { InCombat = true, IsPvp = false, DutyState = DutyState.InProgress });
        world.DeclareRange([
            SimulatedActionSpec.Ogcd(7548, recastMs: 120_000, rangeYalms: 0) with { Level = 32 },
            SimulatedActionSpec.Ogcd(7559, recastMs: 120_000, rangeYalms: 0) with { Level = 44 }
        ]);
        if (activeStatusId != 0)
            world.SetStatuses([new(world.Player.ObjectId, activeStatusId, world.Player.ObjectId, statusRemainingMs, 0)]);

        var kbIn = knockbackInSeconds;
        var plugins = CreateBmrPlugins(() => false, () => false, () => 0, () => float.MaxValue,
            predictedKnockback: () => kbIn);
        var config = new Configuration
        {
            Probe = new ProbeSettings { Enabled = false },
            CombatRoutine = new CombatRoutineSettings { IsEnabled = true, AutoAntiKnockback = autoAntiKnockback }
        };
        var auras = CombatRoutineServiceStubs.Aura();
        using var service = new CombatRoutineService(
            world, auras, CombatRoutineServiceStubs.Client(), world, config, plugins,
            new EncounterTimelineLoader(), null, new WorldProbe(config, world, auras));
        service.IsEnabled = true;

        var dispatcher = new RecordingDispatcher();
        var hotkeys = CreateHotkeys(dispatcher);
        var timeline = new TimelineInterpreter();

        // 连续跑 3 帧：即使第一帧提交仍处于 Submitted 在途态，也不能重复提交第二次。
        for (var i = 0; i < 3; i++)
        {
            world.Advance(100);
            service.ProcessFrame(hotkeys, timeline, dispatcher);
        }

        Assert.Equal(expected ? 1 : 0, world.ActionRequests);
        if (expected)
        {
            var attempt = Assert.Single(service.Snapshot.Attempts);
            Assert.Equal(expectedActionId, attempt.ActualId);
            Assert.Equal(world.Player.ObjectId, attempt.TargetObjectId);
            Assert.NotNull(service.Snapshot.HostState.KnockbackAtMs);
        }
        else
        {
            Assert.Empty(service.Snapshot.Attempts);
        }
    }

    private static CombatRoutineHotkeys CreateHotkeys(RecordingDispatcher dispatcher) =>
        new(new RotationUiService(), dispatcher, new RecordingInput
        {
            State = new(IsFocused: true, IsTyping: false, IsPaused: false, InCombat: true,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false)
        }, new HotkeyCapture());

    private static IDalamudPluginInterface CreateBmrPlugins(Func<bool> forceCancelMechanic, Func<bool> forceCancelAi,
        Func<int> specialModeType, Func<float> specialModeIn,
        Func<float>? timelineKnockback = null, Func<float>? predictedKnockback = null)
    {
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => true,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var movementGate = Gate(() => false);
        var maxCastGate = Gate(() => float.MaxValue);
        var timelineGate = Gate(() => float.MaxValue);
        var cancelGate = Gate(forceCancelMechanic);
        var cancelAiGate = Gate(forceCancelAi);
        var specialModeTypeGate = Gate(specialModeType);
        var specialModeInGate = Gate(specialModeIn);
        var timelineKnockbackGate = Gate(timelineKnockback ?? (() => float.MaxValue));
        var predictedKnockbackGate = Gate(predictedKnockback ?? (() => float.MaxValue));
        return DispatchProxyStub.Create<IDalamudPluginInterface>((method, args) => method.Name switch
        {
            "GetPluginConfigDirectory" => Path.GetTempPath(),
            "get_InstalledPlugins" => new[] { plugin },
            "GetIpcSubscriber" => args?[0] switch
            {
                "BossMod.Movement.IsMoving" => movementGate,
                "BossMod.Hints.MaxCastTime" => maxCastGate,
                "BossMod.Timeline.NextRaidwideIn" => timelineGate,
                "BossMod.Hints.NextRaidwideDamageIn" => timelineGate,
                "BossMod.Timeline.NextTankbusterIn" => timelineGate,
                "BossMod.Hints.NextTankbusterDamageIn" => timelineGate,
                "BossMod.Hints.ForceCancelCastMechanic" => cancelGate,
                "BossMod.Hints.ForceCancelCastMechanicAI" => cancelAiGate,
                "BossMod.Hints.SpecialModeType" => specialModeTypeGate,
                "BossMod.Hints.SpecialModeIn" => specialModeInGate,
                "BossMod.Timeline.NextKnockbackIn" => timelineKnockbackGate,
                "BossMod.Hints.NextKnockbackIn" => predictedKnockbackGate,
                _ => throw new InvalidOperationException("Unexpected IPC.")
            },
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
    }

    private static ICallGateSubscriber<T> Gate<T>(Func<T> invoke) =>
        DispatchProxyStub.Create<ICallGateSubscriber<T>>((method, _) => method.Name switch
        {
            "get_HasFunction" => true,
            "InvokeFunc" => invoke(),
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
}
