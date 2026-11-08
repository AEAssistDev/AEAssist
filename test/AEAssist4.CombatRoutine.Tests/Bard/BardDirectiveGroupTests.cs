using AEAssist.ACR.BardAI.Decision;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// L2 决策空间的形状：每个指令组一位、三首歌各自独立一位（§7 Step 2），
/// 而"哪些位是 Fire、哪些是 Release"必须与 <see cref="BardDirective.ReleaseMask"/> 逐位对齐。
///
/// <para>
/// 这些断言存在的理由是**位号是跨版本契约**：入包 `directive-policy.txt` 的每一行权重
/// 按位号解释，`ReleaseMask` 又被 G0（"全灭时是否还有 Fire 位可用"）直接读。
/// 歌拆三位时唯一的风险就是"顺手改了位号顺序"，而症状在读数上只表现为策略变差；
/// 钉住位号与掩码，改错就当场红。
/// </para>
/// </summary>
public sealed class BardDirectiveGroupTests
{
    // 位号是枚举值本身：`BitOf` 就是 `1 << (值 − 1)`，所以顺序即语义。
    [Fact]
    public void TheBitNumbersStayWhereThePolicyFileExpectsThem()
    {
        Assert.Equal(1, (int)BardDirectiveGroup.Party);
        Assert.Equal(2, (int)BardDirectiveGroup.Finale);
        Assert.Equal(3, (int)BardDirectiveGroup.SongBallad);
        Assert.Equal(4, (int)BardDirectiveGroup.BarragePotion);
        Assert.Equal(5, (int)BardDirectiveGroup.Apex);
        Assert.Equal(6, (int)BardDirectiveGroup.PitchPerfect);
        Assert.Equal(7, (int)BardDirectiveGroup.Bloodletter);
        Assert.Equal(8, (int)BardDirectiveGroup.Resonant);
        Assert.Equal(9, (int)BardDirectiveGroup.Empyreal);
        Assert.Equal(10, (int)BardDirectiveGroup.DotRefresh);
        Assert.Equal(11, (int)BardDirectiveGroup.SongArmy);
        Assert.Equal(12, (int)BardDirectiveGroup.SongMinuet);
        Assert.Equal(12, BardDirective.BitCount);
    }

    // 三首歌都是 Fire：`GreedyCandidates` 把 Fire 位的 gain 记 0 并优先打，Release 位则要 gain > 0。
    [Fact]
    public void TheThreeSongsAreFireGroups()
    {
        Assert.True(BardDirectiveGroups.IsSong(BardDirectiveGroup.SongBallad));
        Assert.True(BardDirectiveGroups.IsSong(BardDirectiveGroup.SongArmy));
        Assert.True(BardDirectiveGroups.IsSong(BardDirectiveGroup.SongMinuet));
        Assert.False(BardDirectiveGroups.IsSong(BardDirectiveGroup.Party));

        Assert.Equal(BardDirectiveMode.Fire, BardDirectiveGroups.ModeOf(BardDirectiveGroup.SongBallad));
        Assert.Equal(BardDirectiveMode.Fire, BardDirectiveGroups.ModeOf(BardDirectiveGroup.SongArmy));
        Assert.Equal(BardDirectiveMode.Fire, BardDirectiveGroups.ModeOf(BardDirectiveGroup.SongMinuet));
    }

    // 掩码仍然是 0x3F0：歌从一位变三位没有把任何 Release 组挤进低四位。
    [Fact]
    public void TheReleaseMaskMatchesTheModeTableBitForBit()
    {
        ushort expected = 0;
        for (var group = 1; group <= BardDirective.BitCount; group++)
        {
            var value = (BardDirectiveGroup)group;
            if (BardDirectiveGroups.ModeOf(value) == BardDirectiveMode.Release)
                expected |= (ushort)(1 << (group - 1));
        }

        Assert.Equal(expected, BardDirective.ReleaseMask);
        Assert.Equal(0x3F0, BardDirective.ReleaseMask);

        // 反过来点一遍 Fire 位：1..4 与 11、12 必须是唯一的非 Release 位（歌拆三位没挤动低四位）。
        for (var group = 1; group <= 4; group++)
            Assert.Equal(BardDirectiveMode.Fire, BardDirectiveGroups.ModeOf((BardDirectiveGroup)group));
    }

    // 每个组至少一个成员，且三个歌 id 各自反查回自己那位（`GroupOf` 是动作 → 位的唯一入口）。
    // 第 8 位是例外：共鸣箭已退休、不受 L2 管（proc 类合法即打恒优），位号只为位向量稳定而保留。
    [Fact]
    public void EveryGroupOwnsAtLeastOneMemberAndTheSongsReverseCleanly()
    {
        for (var group = 1; group <= BardDirective.BitCount; group++)
        {
            var value = (BardDirectiveGroup)group;
            if (value is BardDirectiveGroup.Resonant)
            {
                Assert.True(BardDirectiveGroups.MembersOf(value).IsEmpty, "the retired slot must stay empty");
                continue;
            }

            Assert.False(BardDirectiveGroups.MembersOf(value).IsEmpty, $"{value} has no member action");

            foreach (var actionId in BardDirectiveGroups.MembersOf(value))
                Assert.Equal(value, BardDirectiveGroups.GroupOf(actionId));
        }

        Assert.Equal(BardDirectiveGroup.SongBallad, BardDirectiveGroups.GroupOf(114));
        Assert.Equal(BardDirectiveGroup.SongArmy, BardDirectiveGroups.GroupOf(116));
        Assert.Equal(BardDirectiveGroup.SongMinuet, BardDirectiveGroups.GroupOf(3559));
        Assert.Equal(BardDirectiveGroup.None, BardDirectiveGroups.GroupOf(3562));
        // 共鸣箭现在由 L1 排序：`Judge` 对 `None` 放行，位灭了也照打。
        Assert.Equal(BardDirectiveGroup.None, BardDirectiveGroups.GroupOf(36976));
        Assert.Equal(BardDirectiveVerdict.Allow, DirectiveApplier.Judge(BardDirective.Empty, 36976));
    }
}
