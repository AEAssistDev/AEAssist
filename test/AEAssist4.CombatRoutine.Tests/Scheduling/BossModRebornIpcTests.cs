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
        using var harness = CreateIpc(plugin, Gate(() => moving), Gate(() => 2.3f), Gate(() => 1.4f),
            Gate(() => 2.75f), Gate(() => 1.75f), Gate(() => maxCastTime));
        var ipc = harness.Ipc;
        var frame = DutyFrame();

        Assert.Equal(((long?)2_400, true, (long?)2_750, (long?)1_250), ipc.Read(frame));
        // 缓存命中时不再每帧枚举 InstalledPlugins。
        Assert.Equal(1, harness.InstalledPluginQueries);
        Assert.Equal(((long?)2_400, true, (long?)2_750, (long?)1_250), ipc.Read(frame));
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
        harness.NotifyPluginsChanged();
        Assert.Equal(((long?)3_400, false, (long?)3_750, (long?)0), ipc.Read(frame with { Header = new(2_000, 1, 1) }));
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

        Assert.Equal(((long?)null, true, (long?)null, (long?)null), ipc.Read(frame));
        predicted = -0.2f;
        Assert.Equal(((long?)null, true, (long?)null, (long?)null), ipc.Read(frame));
        predicted = 1.25f;
        Assert.Equal(((long?)2_250, true, (long?)null, (long?)null), ipc.Read(frame));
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
        ICallGateSubscriber<float>? maxCastTime = null) =>
        new(plugin, movement, timeline, prediction, tankTimeline, tankPrediction, maxCastTime);

    private sealed class IpcHarness : IDisposable
    {
        private IDalamudPluginInterface.ActivePluginsChangedDelegate? _activePluginsChanged;

        public IpcHarness(IExposedPlugin plugin, ICallGateSubscriber<bool> movement,
            ICallGateSubscriber<float> timeline, ICallGateSubscriber<float> prediction,
            ICallGateSubscriber<float>? tankTimeline, ICallGateSubscriber<float>? tankPrediction,
            ICallGateSubscriber<float>? maxCastTime)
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
