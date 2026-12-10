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
        var ipc = CreateIpc(plugin, Gate(() => moving), Gate(() => 2.3f), Gate(() => 1.4f));
        var frame = DutyFrame();

        Assert.Equal(((long?)2_400, true), ipc.Read(frame));
        var outside = frame with { Encounter = frame.Encounter with { DutyState = DutyState.None } };
        Assert.Equal(default, ipc.Read(outside));
        var complete = frame with { Encounter = frame.Encounter with { DutyState = DutyState.Complete } };
        Assert.Equal(default, ipc.Read(complete));

        loaded = false; // IPC 对端仍可拿到句柄，但插件已不在运行。
        Assert.Equal(default, ipc.Read(frame));
        loaded = true;
        moving = false;
        Assert.Equal(((long?)3_400, false), ipc.Read(frame with { Header = new(2_000, 1, 1) }));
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
        var ipc = CreateIpc(plugin, Gate(() => true),
            Gate<float>(() => throw new InvalidOperationException("Provider unloaded.")), Gate(() => predicted));
        var frame = DutyFrame();

        Assert.Equal(((long?)null, true), ipc.Read(frame));
        predicted = -0.2f;
        Assert.Equal(((long?)null, true), ipc.Read(frame));
        predicted = 1.25f;
        Assert.Equal(((long?)2_250, true), ipc.Read(frame));
    }

    [Fact]
    public void UnavailablePluginListLeavesTheFrameWithoutBossModHints()
    {
        var plugins = DispatchProxyStub.Create<IDalamudPluginInterface>((method, _) =>
            throw new NotSupportedException(method.Name));
        var ipc = new BossModRebornIpc(plugins);

        Assert.Equal(default, ipc.Read(DutyFrame()));
    }

    private static CombatFrame DutyFrame() => default(CombatFrame) with
    {
        Header = new(1_000, 1, 1),
        Encounter = default(EncounterSnapshot) with { InCombat = true, IsPvp = false, DutyState = DutyState.InProgress }
    };

    private static BossModRebornIpc CreateIpc(IExposedPlugin plugin, ICallGateSubscriber<bool> movement,
        ICallGateSubscriber<float> timeline, ICallGateSubscriber<float> prediction) =>
        new(DispatchProxyStub.Create<IDalamudPluginInterface>((method, args) => method.Name switch
        {
            "get_InstalledPlugins" => new[] { plugin },
            "GetIpcSubscriber" => args?[0] switch
            {
                "BossMod.Movement.IsMoving" => movement,
                "BossMod.Timeline.NextRaidwideIn" => timeline,
                "BossMod.Hints.NextRaidwideDamageIn" => prediction,
                _ => throw new InvalidOperationException("Unexpected IPC.")
            },
            _ => DispatchProxyStub.Default(method.ReturnType)
        }));

    private static ICallGateSubscriber<T> Gate<T>(Func<T> invoke) =>
        DispatchProxyStub.Create<ICallGateSubscriber<T>>((method, _) => method.Name switch
        {
            "get_HasFunction" => true,
            "InvokeFunc" => invoke(),
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
}
