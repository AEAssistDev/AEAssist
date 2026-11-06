using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// P6 的「直伤动作」口径：<see cref="BardEpisodeRunner.IsDirectDamageId"/> 现在按 `BardActions` 反查
/// （有基础威力、且不带歌 / 爆发开关 / 防御标签），不再手写 16 个 id。这条测试把**结果集合**钉死：
/// catalog 增删动作、改 id、或调整标签，都会让这 16 个 id 的判定变化，从而红在这里。
/// </summary>
public class BardDirectDamageCatalogTests
{
    // P6 落地时那 16 个 id（伤害 GCD + 伤害 oGCD）。顺序无关，只比集合。
    private static readonly uint[] P6DirectDamageIds =
    [
        16495, 7409, 7406, 7407, 3560, 16496, 25784, 36976, 36977,
        36975, 3558, 7404, 3562, 117, 25783, 16494,
    ];

    [Fact]
    public void TheP6DirectDamageIdsAreStillDirectDamage()
    {
        foreach (var id in P6DirectDamageIds)
            Assert.True(BardEpisodeRunner.IsDirectDamageId(id), $"{id} 应该是直伤动作（P6 口径）");
    }

    [Fact]
    public void NoOtherCatalogActionCountsAsDirectDamage()
    {
        for (var index = 0; index < BardActions.Count; index++)
        {
            var def = BardActions.Of((BardAction)index);
            if (Array.IndexOf(P6DirectDamageIds, def.CanonicalId) >= 0)
                continue;

            Assert.False(
                BardEpisodeRunner.IsDirectDamageId(def.CanonicalId),
                $"`{def.Key.Value}`（{def.CanonicalId}）不该算直伤：歌 / 爆发开关 / 防御不算进分母");
        }
    }

    [Fact]
    public void UnknownIdsAreNotDirectDamage()
    {
        // catalog 之外的 id（含 0，那是爆发药条目的占位）一律不算。
        Assert.False(BardEpisodeRunner.IsDirectDamageId(0u));
        Assert.False(BardEpisodeRunner.IsDirectDamageId(1u));
        Assert.False(BardEpisodeRunner.IsDirectDamageId(uint.MaxValue));
    }
}

