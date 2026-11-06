using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 第二个敌对落点：**路由要精确，而且不设开关时一格都不能挪**。
///
/// <para>
/// 这一层在 2026-10-31 第一次实现时串了目标——世界侧第二个落点的 DoT 跳全被贴成主 boss 的
/// actor id，主目标那些窗口凭空多出 1400 多个世界跳，`coverageExcess` 146/148 个窗口、DoT
/// 覆盖率从 74.2 % 塌到 24.9 %。读数看起来像"双目标把 DoT 弄坏了"，实际是**串目标**。
/// 这些测试钉的就是"串目标"这件事的两个面：路由只认 `boss2`，以及换算表只给第二个落点用。
/// </para>
/// </summary>
public sealed class SecondTargetTests
{
    /// <summary>
    /// `boss2` 才进第二落点；`party` / `add` / `boss` 一格都不许挪。
    ///
    /// <para>
    /// 这是 §5.5 那次 93.8 % → 76.6 % 的直接教训：`ClassifyTarget` 的 `party` 档里同时有
    /// "另一个 boss"和"小怪"，把整个 `party` 挪到第二落点会让本该打主 boss 的施法全部落空。
    /// 第 45 轮补出独立的 `boss2` 档之后，第二落点只认这一档。
    /// </para>
    /// </summary>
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
    /// 没打开第二落点时，连 `boss2` 也打主目标——读数必须与单目标重放逐位相同。
    ///
    /// <para>
    /// 这条钉的是**开关本身的语义**（`SECOND_TARGET=0` 时一格都不许挪），不是"默认值是什么"。
    /// 默认值在 2026-11-01 从"关"翻成"开"（见 <see cref="FidelityFightRunner.SecondTargetEnabled"/>）：
    /// 默认关的后果是把另一个 boss 的 DoT 施加全砸到主目标上，与「不能把 add 合并为 boss」同类。
    /// </para>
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
    /// 开关默认**开**：不设环境变量、或设成 `1`，都启用；只有显式 `0` 才关。
    ///
    /// <para>
    /// 这条是把默认值写死的地方。2026-11-01 之前"默认关"的理由是"口径未决"，但默认关本身是一个
    /// 有方向的选择——它把日志算在另一个 boss 上的 DoT 施加白送给主目标（m2s 20 份里 371 发）。
    /// 所以默认值不能悄悄回到"关"：那会让 `dot-all-targets` 的残差重新变成 383 个窗口而没有任何
    /// 测试转红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSecondSlotIsOnUnlessTheSwitchSaysZero()
    {
        Assert.True(FidelityFightRunner.SecondTargetEnabled(null));
        Assert.True(FidelityFightRunner.SecondTargetEnabled(string.Empty));
        Assert.True(FidelityFightRunner.SecondTargetEnabled("1"));
        Assert.False(FidelityFightRunner.SecondTargetEnabled("0"));
    }

    /// <summary>
    /// 只有真的出现 `boss2` 才要第二个落点；否则世界多铺一格会改掉世界的动态。
    /// </summary>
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
