using AEAssist4.Framework.MemApi;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 在独立测试进程中以安装的 SDK 结构验证有界原生数据复制与伤害槽位解析。
public sealed unsafe class EnemyAoePacketTests
{
    [Fact]
    public void NativeCopyAcceptsUniqueDamageTargetsAndRejectsInvalidPointers()
    {
        Assert.Equal(0x28, sizeof(ActionEffectHandler.Header));
        Assert.Equal(64, sizeof(ActionEffectHandler.TargetEffects));
        Assert.Equal(8, sizeof(GameObjectId));
        var meta = new ActionEffectHandler.Header { ActionId = 400, ActionType = (byte)ActionType.Action, NumTargets = 5 };
        var effects = stackalloc ActionEffectHandler.TargetEffects[5];
        var targets = stackalloc ulong[] { 101, 102, 103, 104, 104 };
        new Span<ActionEffectHandler.TargetEffects>(effects, 5).Clear();
        for (var index = 0; index < 5; index++)
            effects[index].Effects[0] = new ActionEffectHandler.Effect { Type = 3, Value = 50 };
        effects[0].Effects[0] = new ActionEffectHandler.Effect { Type = 3, Param0 = 6 };

        Assert.True(MemApiEnemyActionEffects.TryReadDamagedTargets(20, &meta, effects, (GameObjectId*)targets, 9, out var recorded));
        Assert.Equal(new ulong[] { 101, 102, 103, 104 }, recorded.DamagedTargets.ToArray());

        effects[1].Effects[0] = new ActionEffectHandler.Effect { Type = 3, Value = 50, Param4 = 0x80 };
        Assert.False(MemApiEnemyActionEffects.TryReadDamagedTargets(20, &meta, effects, (GameObjectId*)targets, 9, out _));
        Assert.False(MemApiEnemyActionEffects.TryReadDamagedTargets(20, (ActionEffectHandler.Header*)1, effects, (GameObjectId*)targets, 9, out _));
        Assert.False(MemApiEnemyActionEffects.TryReadDamagedTargets(20, &meta, (ActionEffectHandler.TargetEffects*)1, (GameObjectId*)targets, 9, out _));
        meta.NumTargets = 33;
        Assert.False(MemApiEnemyActionEffects.TryReadDamagedTargets(20, &meta, effects, (GameObjectId*)targets, 9, out _));
    }
}
