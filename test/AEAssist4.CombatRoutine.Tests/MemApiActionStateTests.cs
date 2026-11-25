using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Xunit;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证真机帧的动作状态按替换后的技能和有效等级发布。</summary>
public sealed class MemApiActionStateTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void QueuableGcdRequiresBothNativeUnlockAndEnoughLevels(bool nativeUnlock, bool levelEnough, bool usable)
    {
        const uint canonicalId = 123;
        const uint adjustedId = 456;
        var client = DispatchProxyStub.Create<IClientState>((method, _) => method.Name == "get_IsLoggedIn"
            ? true : DispatchProxyStub.Default(method.ReturnType));
        var player = DispatchProxyStub.Create<IPlayerCharacter>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var objects = DispatchProxyStub.Create<IObjectTable>((method, _) => method.Name == "get_LocalPlayer"
            ? player : DispatchProxyStub.Default(method.ReturnType));
        var targets = DispatchProxyStub.Create<ITargetManager>((method, _) => DispatchProxyStub.Default(method.ReturnType));
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) => method.Name switch
        {
            nameof(IMemApiAction.CheckActionChange) => adjustedId,
            nameof(IMemApiAction.IsUnlocked) => nativeUnlock,
            nameof(IMemApiAction.IsLevelEnough) => (uint)args![0]! == adjustedId && levelEnough,
            nameof(IMemApiAction.GetCooldownMs) => 400f,
            nameof(IMemApiAction.CanQueueGcd) or nameof(IMemApiAction.IsResourceSufficient) => true,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var source = new MemApiCombatFrameSnapshotSource(
            clientState: client, playerState: null!, objectTable: objects, partyList: null!, targetManager: targets,
            condition: null!, jobGauges: null!, countdown: null!, duty: null!, actions: actions, combat: null!,
            target: null!, potions: null!, clock: null!, data: null!);
        ActionSamplerEntry entry = new(new("tool"), canonicalId, (byte)ContractActionKind.Gcd,
            (byte)ActionTargetCompatibility.Hostile, RequiresReplacementResolution: true);
        var states = new ActionStateSnapshot[1];

        Assert.True(source.TryCopyActionStates([entry], states, out var count));

        Assert.Equal(1, count);
        Assert.Equal(adjustedId, states[0].ResolvedId);
        Assert.Equal(400, states[0].CooldownRemainingMs);
        Assert.Equal(usable, states[0].IsUnlocked);
        Assert.Equal(usable, states[0].IsUsable);
    }
}
