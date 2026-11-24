using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 第二个敌对落点：路由只认 `boss2`，且不设开关时一格都不能挪。
/// 串目标会让第二个落点的 DoT 跳贴成主 boss 的 actor id，`coverageExcess` 撑满、DoT 覆盖率塌陷；
/// 读数看起来像「双目标把 DoT 弄坏了」，实际是串目标。
/// </summary>
public sealed class SecondTargetTests
{
    /// <summary>`boss2` 才进第二落点；`party` / `add` / `boss` 一格都不许挪。</summary>
    [Fact]
    public void OnlyTheSecondBossBucketMovesToTheSecondSlot()
    {
        Assert.Equal(
            TrainingWorld.SecondaryTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("boss2"), secondTarget: true));

        foreach (var other in new[] { "boss", "party", "add", "self", "none", "" })
        {
            Assert.Equal(
                TrainingWorld.MainTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row(other), secondTarget: true));
        }
    }

    /// <summary>
    /// 没打开第二落点时连 `boss2` 也打主目标，读数与单目标重放逐位相同。
    /// 默认值是「开」（见 <see cref="FidelityFightRunner.SecondTargetEnabled"/>）：默认关会把另一个 boss 的 DoT 施加砸到主目标上。
    /// </summary>
    [Fact]
    public void WithoutTheSecondSlotEveryHostileRowStaysOnTheMainTarget()
    {
        foreach (var target in new[] { "boss", "boss2", "party", "add" })
        {
            Assert.Equal(
                TrainingWorld.MainTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row(target), secondTarget: false));
        }
    }

    /// <summary>
    /// 开关默认开：不设环境变量、或设成 `1` 都用；只有显式 `0` 才关。
    /// 默认关会让日志算在另一个 boss 上的 DoT 施加白送给主目标，残差变大而没有任何测试转红。
    /// </summary>
    [Fact]
    public void TheSecondSlotIsOnUnlessTheSwitchSaysZero()
    {
        Assert.True(FidelityFightRunner.SecondTargetEnabled(null));
        Assert.True(FidelityFightRunner.SecondTargetEnabled(string.Empty));
        Assert.True(FidelityFightRunner.SecondTargetEnabled("1"));
        Assert.False(FidelityFightRunner.SecondTargetEnabled("0"));
    }

    /// <summary>只有真的出现 `boss2` 才要第二个落点；否则世界多铺一格会改掉世界的动态。</summary>
    [Fact]
    public void ASequenceWithoutASecondBossBucketNeverAsksForASecondSlot()
    {
        Assert.False(DirectWorldReplay.NeedsSecondTarget(Sequence(("boss", 7_407), ("party", 7_409))));
        Assert.True(DirectWorldReplay.NeedsSecondTarget(Sequence(("boss", 7_407), ("boss2", 7_409))));
    }

    private static FflogsReferenceSequence.ActionRow Row(string target) => new()
    {
        T = 1_000,
        Id = 7_407,
        Name = string.Empty,
        Kind = "gcd",
        Mapped = true,
        Target = target,
    };

    private static FflogsReferenceSequence Sequence(params (string Target, long Id)[] rows)
    {
        var actions = new FflogsReferenceSequence.ActionRow[rows.Length];
        for (var index = 0; index < rows.Length; index++)
        {
            actions[index] = new FflogsReferenceSequence.ActionRow
            {
                T = 1_000 + (index * 2_500),
                Id = rows[index].Id,
                Name = string.Empty,
                Kind = "gcd",
                Mapped = true,
                Target = rows[index].Target,
            };
        }

        return new FflogsReferenceSequence
        {
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHSECOND",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = 20_000,
            Actions = [.. actions],
        };
    }
}
