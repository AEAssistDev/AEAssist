using System.Text.Json.Nodes;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// stats section：真机上"2500ms 基准 → 技能速度 → 实际 GCD"这条链的唯一取数口。
// 断言的是**字段与单位**，不是公式——公式的权威值来自游戏复唱组，不在这个 provider 里重算。
public sealed class DebugRpcStatsSectionTests
{
    [Fact]
    public void StatsSectionExposesSkillSpeedAndGameGcd()
    {
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name switch
        {
            "get_SkillSpeed" => (uint?)1162,
            "get_SpellSpeed" => (uint?)420,
            "get_CriticalHit" => (uint?)3_200,
            "get_DirectHit" => (uint?)2_000,
            "get_Determination" => (uint?)3_220,
            "GetGCDDurationMs" => 2415f,
            "GetRemainingGCDMs" => 1200f,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var provider = new PlayerStatsDebugStateProvider(actions);
        var target = new JsonObject();

        Assert.True(provider.Project("stats", target, DebugProjectionLimits.Default));
        Assert.Equal(1162u, target["skillSpeed"]!.GetValue<uint>());
        Assert.Equal(420u, target["spellSpeed"]!.GetValue<uint>());
        // 伤害判定的三个面板属性（模拟器用 --crit/--dh/--det 把它们喂进世界）。
        Assert.Equal(3_200u, target["criticalHit"]!.GetValue<uint>());
        Assert.Equal(2_000u, target["directHit"]!.GetValue<uint>());
        Assert.Equal(3_220u, target["determination"]!.GetValue<uint>());
        Assert.Equal(2500, target["gcdBaseMs"]!.GetValue<int>());
        Assert.Equal(2415f, target["gcdDurationMs"]!.GetValue<float>());
        Assert.Equal(1200f, target["gcdRemainingMs"]!.GetValue<float>());
        Assert.Equal(85f, target["gcdReductionMs"]!.GetValue<float>());
    }

    [Fact]
    public void UnreadableSpeedStaysNullInsteadOfZero()
    {
        // null 是"这版读不到"；0 会被读成"技能速度是 0、GCD 2500 是正常的"——那是乐观默认值。
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name switch
        {
            "GetGCDDurationMs" => 0f,
            "GetRemainingGCDMs" => 0f,
            _ => DispatchProxyStub.Default(method.ReturnType)
        });
        var provider = new PlayerStatsDebugStateProvider(actions);
        var target = new JsonObject();

        Assert.True(provider.Project("stats", target, DebugProjectionLimits.Default));
        Assert.Null(target["skillSpeed"]);
        Assert.Null(target["criticalHit"]);
        Assert.Null(target["directHit"]);
        Assert.Null(target["determination"]);
        Assert.Null(target["gcdReductionMs"]);
    }

    [Fact]
    public void OtherSectionsAreNotClaimed()
    {
        var actions = DispatchProxyStub.Create<IMemApiAction>((_, _) => null);
        var provider = new PlayerStatsDebugStateProvider(actions);

        Assert.False(provider.Project("state", new JsonObject(), DebugProjectionLimits.Default));
    }
}
