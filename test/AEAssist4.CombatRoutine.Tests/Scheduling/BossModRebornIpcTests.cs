using AEAssist4.CombatRoutine.Contracts;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟 Dalamud 的插件装卸与 IPC 响应，验证每帧提示不会泄露到副本外。
public sealed class BossModRebornIpcTests
{
    [Fact]
    public void HintsExpireWhenLeavingDutyOrUnloadingThePlugin()
    {
        var loaded = true;
        var moving = true;
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => loaded,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var maxCastTime = 1.25f;
        var forceCancel = false;
        using var harness = CreateIpc(plugin, Gate(() => moving), Gate(() => 2.3f), Gate(() => 1.4f),
            Gate(() => 2.75f), Gate(() => 1.75f), Gate(() => maxCastTime), Gate(() => forceCancel));
        var ipc = harness.Ipc;
        var frame = DutyFrame();

        Assert.Equal(((long?)2_400, true, (long?)2_750, (long?)1_250, false, false, (long?)null), ipc.Read(frame));
        // 缓存命中时不再每帧枚举 InstalledPlugins。
        Assert.Equal(1, harness.InstalledPluginQueries);
        Assert.Equal(((long?)2_400, true, (long?)2_750, (long?)1_250, false, false, (long?)null), ipc.Read(frame));
        Assert.Equal(1, harness.InstalledPluginQueries);

        var outside = frame with { Encounter = frame.Encounter with { DutyState = DutyState.None } };
        Assert.Equal(default, ipc.Read(outside));
        var complete = frame with { Encounter = frame.Encounter with { DutyState = DutyState.Complete } };
        Assert.Equal(default, ipc.Read(complete));

        loaded = false; // IPC 对端仍可拿到句柄，但插件已不在运行。
        harness.NotifyPluginsChanged();
        Assert.Equal(default, ipc.Read(frame));
        Assert.Equal(2, harness.InstalledPluginQueries);

        loaded = true;
        moving = false;
        maxCastTime = 0;
        forceCancel = true;
        harness.NotifyPluginsChanged();
        Assert.Equal(((long?)3_400, false, (long?)3_750, (long?)0, true, false, (long?)null), ipc.Read(frame with { Header = new(2_000, 1, 1) }));
        Assert.Equal(3, harness.InstalledPluginQueries);

        maxCastTime = float.NaN;
        Assert.Null(ipc.Read(frame).MaxCastTimeMs);
        maxCastTime = float.MaxValue;
        Assert.Null(ipc.Read(frame).MaxCastTimeMs);
        Assert.Equal(3, harness.InstalledPluginQueries);

        ipc.Dispose();
        Assert.False(harness.HasSubscribers);
    }

    [Fact]
    public void FailedOrInvalidRaidwideEndpointsLeaveMovementAvailable()
    {
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => true,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var predicted = float.MaxValue;
        using var harness = CreateIpc(plugin, Gate(() => true),
            Gate<float>(() => throw new InvalidOperationException("Provider unloaded.")), Gate(() => predicted));
        var ipc = harness.Ipc;
        var frame = DutyFrame();

        Assert.Equal(((long?)null, true, (long?)null, (long?)null, false, false, (long?)null), ipc.Read(frame));
        predicted = -0.2f;
        Assert.Equal(((long?)null, true, (long?)null, (long?)null, false, false, (long?)null), ipc.Read(frame));
        predicted = 1.25f;
        Assert.Equal(((long?)2_250, true, (long?)null, (long?)null, false, false, (long?)null), ipc.Read(frame));
    }

    [Fact]
    public void ForceCancelCastReadsMechanicAndAiChannelsInOrOutOfCombatAndFallsBackOnError()
    {
        var loaded = true;
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => loaded,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var cancelMechanic = false;
        var cancelAi = false;
        var throwMechanic = false;
        using var harness = CreateIpc(plugin, Gate(() => false), Gate(() => float.MaxValue), Gate(() => float.MaxValue),
            forceCancelCast: Gate(() => throwMechanic ? throw new InvalidOperationException("Channel error.") : cancelMechanic),
            forceCancelCastAi: Gate(() => cancelAi));
        var ipc = harness.Ipc;
        var inCombat = DutyFrame();
        var outOfCombat = inCombat with { Encounter = inCombat.Encounter with { InCombat = false } };

        Assert.False(ipc.Read(inCombat).ForceCancelCast);
        cancelMechanic = true;
        Assert.True(ipc.Read(inCombat).ForceCancelCast);
        Assert.True(ipc.Read(outOfCombat).ForceCancelCast);

        // 主机制通道异常时仍读取 AI 强断通道。
        throwMechanic = true;
        Assert.False(ipc.Read(inCombat).ForceCancelCast);
        cancelAi = true;
        Assert.True(ipc.Read(inCombat).ForceCancelCast);

        // 退出副本或卸载插件后不再触发强断。
        Assert.False(ipc.Read(inCombat with { Encounter = inCombat.Encounter with { DutyState = DutyState.None } }).ForceCancelCast);
        loaded = false;
        harness.NotifyPluginsChanged();
        Assert.False(ipc.Read(inCombat).ForceCancelCast);
    }

    [Fact]
    public void PyreticSpecialModeSuppressesOnlyWithinLeadWindowOrWhileActive()
    {
        var loaded = true;
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => loaded,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var modeType = 0;
        var modeIn = float.MaxValue;
        var throwModeIn = false;
        using var harness = CreateIpc(plugin, Gate(() => false), Gate(() => float.MaxValue), Gate(() => float.MaxValue),
            specialModeType: Gate(() => modeType),
            specialModeIn: Gate(() => throwModeIn ? throw new InvalidOperationException("Channel error.") : modeIn));
        var ipc = harness.Ipc;
        var inCombat = DutyFrame();
        var outOfCombat = inCombat with { Encounter = inCombat.Encounter with { InCombat = false } };

        Assert.False(ipc.Read(inCombat).SuppressActions);

        // Pyretic 距离判定超过阈值时不停手。
        modeType = 1;
        modeIn = 2.5f;
        Assert.False(ipc.Read(inCombat).SuppressActions);

        // 进入 1.0s 前置窗或已生效（<= 0）时停手（副本内脱战前夕/中同样适用）。
        modeIn = 1.0f;
        Assert.True(ipc.Read(inCombat).SuppressActions);
        modeIn = 0.4f;
        Assert.True(ipc.Read(outOfCombat).SuppressActions);
        modeIn = 0f;
        Assert.True(ipc.Read(inCombat).SuppressActions);
        modeIn = -1.5f;
        Assert.True(ipc.Read(inCombat).SuppressActions);

        // 非 Pyretic 模式（0=Normal, 2=NoMovement, 3=Freezing）不触发停手。
        modeIn = 0.2f;
        foreach (var other in new[] { 0, 2, 3, 4 })
        {
            modeType = other;
            Assert.False(ipc.Read(inCombat).SuppressActions);
        }

        // 无效时间值或通道异常不触发停手。
        modeType = 1;
        foreach (var invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
        {
            modeIn = invalid;
            Assert.False(ipc.Read(inCombat).SuppressActions);
        }
        throwModeIn = true;
        Assert.False(ipc.Read(inCombat).SuppressActions);

        // 退出副本或卸载插件后不触发停手。
        throwModeIn = false;
        modeIn = 0.2f;
        Assert.True(ipc.Read(inCombat).SuppressActions);
        Assert.False(ipc.Read(inCombat with { Encounter = inCombat.Encounter with { DutyState = DutyState.None } }).SuppressActions);
        loaded = false;
        harness.NotifyPluginsChanged();
        Assert.False(ipc.Read(inCombat).SuppressActions);
    }

    [Fact]
    public void KnockbackPredictionMergesTimelineAndHintsWithinLeadWindow()
    {
        var loaded = true;
        var plugin = DispatchProxyStub.Create<IExposedPlugin>((method, _) => method.Name switch
        {
            "get_InternalName" => "BossModReborn",
            "get_IsLoaded" => loaded,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var kbTimeline = float.MaxValue;
        var kbHints = float.MaxValue;
        var throwTimeline = false;
        using var harness = CreateIpc(plugin, Gate(() => false), Gate(() => float.MaxValue), Gate(() => float.MaxValue),
            knockbackTimeline: Gate(() => throwTimeline ? throw new InvalidOperationException("Channel error.") : kbTimeline),
            knockbackPrediction: Gate(() => kbHints));
        var ipc = harness.Ipc;
        var frame = DutyFrame();

        Assert.Null(ipc.Read(frame).KnockbackAtMs);

        // 超过 3.0s、<= 0 或无效值忽略；3.0s 内取两者较早值。
        kbTimeline = 3.5f;
        kbHints = 3.1f;
        Assert.Null(ipc.Read(frame).KnockbackAtMs);

        kbTimeline = 2.4f;
        kbHints = 1.8f;
        Assert.Equal(2_800L, ipc.Read(frame).KnockbackAtMs);

        kbTimeline = 1.2f;
        Assert.Equal(2_200L, ipc.Read(frame).KnockbackAtMs);

        // 单侧异常或无效值时另一侧仍正常工作。
        throwTimeline = true;
        kbHints = 2.5f;
        Assert.Equal(3_500L, ipc.Read(frame).KnockbackAtMs);

        kbHints = -0.1f;
        Assert.Null(ipc.Read(frame).KnockbackAtMs);
        kbHints = float.NaN;
        Assert.Null(ipc.Read(frame).KnockbackAtMs);

        // 脱战、出本或卸载插件后返回 null。
        throwTimeline = false;
        kbTimeline = 1.5f;
        Assert.Null(ipc.Read(frame with { Encounter = frame.Encounter with { InCombat = false } }).KnockbackAtMs);
        Assert.Null(ipc.Read(frame with { Encounter = frame.Encounter with { DutyState = DutyState.None } }).KnockbackAtMs);
        loaded = false;
        harness.NotifyPluginsChanged();
        Assert.Null(ipc.Read(frame).KnockbackAtMs);
    }

    [Fact]
    public void UnavailablePluginListLeavesTheFrameWithoutBossModHints()
    {
        var plugins = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) =>
            throw new NotSupportedException(method.Name));
        using var ipc = new BossModRebornIpc(plugins);

        Assert.Equal(default, ipc.Read(DutyFrame()));
    }

    private static CombatFrame DutyFrame() => default(CombatFrame) with
    {
        Header = new(1_000, 1, 1),
        Encounter = default(EncounterSnapshot) with { InCombat = true, IsPvp = false, DutyState = DutyState.InProgress }
    };

    private static IpcHarness CreateIpc(IExposedPlugin plugin, ICallGateSubscriber<bool> movement,
        ICallGateSubscriber<float> timeline, ICallGateSubscriber<float> prediction,
        ICallGateSubscriber<float>? tankTimeline = null, ICallGateSubscriber<float>? tankPrediction = null,
        ICallGateSubscriber<float>? maxCastTime = null,
        ICallGateSubscriber<bool>? forceCancelCast = null,
        ICallGateSubscriber<bool>? forceCancelCastAi = null,
        ICallGateSubscriber<int>? specialModeType = null,
        ICallGateSubscriber<float>? specialModeIn = null,
        ICallGateSubscriber<float>? knockbackTimeline = null,
        ICallGateSubscriber<float>? knockbackPrediction = null) =>
        new(plugin, movement, timeline, prediction, tankTimeline, tankPrediction, maxCastTime, forceCancelCast, forceCancelCastAi, specialModeType, specialModeIn, knockbackTimeline, knockbackPrediction);

    private sealed class IpcHarness : IDisposable
    {
        private IDalamudPluginInterface.ActivePluginsChangedDelegate? _activePluginsChanged;

        public IpcHarness(IExposedPlugin plugin, ICallGateSubscriber<bool> movement,
            ICallGateSubscriber<float> timeline, ICallGateSubscriber<float> prediction,
            ICallGateSubscriber<float>? tankTimeline, ICallGateSubscriber<float>? tankPrediction,
            ICallGateSubscriber<float>? maxCastTime,
            ICallGateSubscriber<bool>? forceCancelCast,
            ICallGateSubscriber<bool>? forceCancelCastAi,
            ICallGateSubscriber<int>? specialModeType,
            ICallGateSubscriber<float>? specialModeIn,
            ICallGateSubscriber<float>? knockbackTimeline,
            ICallGateSubscriber<float>? knockbackPrediction)
        {
            var plugins = DispatchProxyStub.Create<IDalamudPluginInterface>((method, args) =>
            {
                switch (method.Name)
                {
                    case "get_InstalledPlugins":
                        InstalledPluginQueries++;
                        return new[] { plugin };
                    case "add_ActivePluginsChanged":
                        _activePluginsChanged += (IDalamudPluginInterface.ActivePluginsChangedDelegate)args![0]!;
                        return null;
                    case "remove_ActivePluginsChanged":
                        _activePluginsChanged -= (IDalamudPluginInterface.ActivePluginsChangedDelegate)args![0]!;
                        return null;
                    case "GetIpcSubscriber":
                        return args?[0] switch
                        {
                            "BossMod.Movement.IsMoving" => movement,
                            "BossMod.Timeline.NextRaidwideIn" => timeline,
                            "BossMod.Hints.NextRaidwideDamageIn" => prediction,
                            "BossMod.Timeline.NextTankbusterIn" => tankTimeline,
                            "BossMod.Hints.NextTankbusterDamageIn" => tankPrediction,
                            "BossMod.Hints.MaxCastTime" => maxCastTime,
                            "BossMod.Hints.ForceCancelCastMechanic" => forceCancelCast,
                            "BossMod.Hints.ForceCancelCastMechanicAI" => forceCancelCastAi,
                            "BossMod.Hints.SpecialModeType" => specialModeType,
                            "BossMod.Hints.SpecialModeIn" => specialModeIn,
                            "BossMod.Timeline.NextKnockbackIn" => knockbackTimeline,
                            "BossMod.Hints.NextKnockbackIn" => knockbackPrediction,
                            _ => throw new InvalidOperationException("Unexpected IPC.")
                        };
                    default:
                        return DispatchProxyStub.Default(method.ReturnType);
                }
            });
            Ipc = new BossModRebornIpc(plugins);
        }

        public BossModRebornIpc Ipc { get; }
        public int InstalledPluginQueries { get; private set; }
        public bool HasSubscribers => _activePluginsChanged is not null;

        public void NotifyPluginsChanged() => _activePluginsChanged?.Invoke(null!);

        public void Dispose() => Ipc.Dispose();
    }

    private static ICallGateSubscriber<T> Gate<T>(Func<T> invoke) =>
        DispatchProxyStub.Create<ICallGateSubscriber<T>>((method, _) => method.Name switch
        {
            "get_HasFunction" => true,
            "InvokeFunc" => invoke(),
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
}
