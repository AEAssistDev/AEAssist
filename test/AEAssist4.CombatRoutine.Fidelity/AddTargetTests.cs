using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 小怪落点：**只对"不可能落在 AoE 哨兵上"的单目标 DoT 动作开这个口**，而且不设开关时一格都不挪。
///
/// <para>
/// 这一层钉的是 §5.2 第 6 条那句「不能为了匹配把 add 合并为 boss」。修复前 m2s 的 `party` 桶里
/// 309 条 DoT 施加（原始 `events.jsonl` 按 `targetID` 符号数，`dotNeg=0`，全是真实小怪）在两种
/// `SECOND_TARGET` 配置下都落主 boss，正是判据禁止的"合并"。
/// </para>
/// <para>
/// 开口只开给 `7406`/`7407`/`3560`（三条单目标 DoT）：`party` 还混着负 targetID 的环境 AoE 哨兵，
/// 而 AoE 打小怪本来就该由主目标代表。单目标动作不可能是 AoE 落点，所以对这一族**不存在歧义**——
/// 这正是 §36「`party` 分不出来所以不猜」那条经验的一个有依据的例外。
/// </para>
/// </summary>
public sealed class AddTargetTests
{
    /// <summary>`party` 上的三条 DoT 进小怪格；其余 `party` 动作一格都不许挪。</summary>
    [Fact]
    public void OnlyAddTargetDotCastsMoveToTheAddSlot()
    {
        foreach (var dot in new long[] { 7_406, 7_407, 3_560 })
        {
            Assert.Equal(
                TrainingWorld.AddTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row("party", dot), secondTarget: false, addTarget: true));
        }

        // 同样是 `party`，但这些不是单目标 DoT：留在主目标。
        foreach (var other in new long[] { 7_409, 16_495, 3_558, 7_404 })
        {
            Assert.Equal(
                TrainingWorld.MainTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row("party", other), secondTarget: false, addTarget: true));
        }
    }

    /// <summary>三条 DoT 打在 `boss` / `boss2` / `self` 上时，一个都不进小怪格。</summary>
    [Fact]
    public void ADotCastOnANonAddBucketStaysWhereItWas()
    {
        foreach (var target in new[] { "boss", "boss2", "self", "none", string.Empty })
        {
            Assert.Equal(
                TrainingWorld.MainTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row(target, 7_406), secondTarget: false, addTarget: true));
        }
    }

    /// <summary>
    /// 没打开小怪落点时，连 `party` 上的 DoT 也打主目标——读数必须与改动前逐位相同。
    /// </summary>
    [Fact]
    public void WithoutTheAddSlotEveryHostileRowStaysOnTheMainTarget()
    {
        foreach (var target in new[] { "boss", "boss2", "party", "add" })
        {
            Assert.Equal(
                TrainingWorld.MainTargetObjectId,
                DirectWorldReplay.HostileTargetFor(Row(target, 7_406), secondTarget: false, addTarget: false));
        }
    }

    /// <summary>
    /// 两个落点同时打开时各走各的：`boss2` 去第二 boss，`party` 上的 DoT 去小怪格。
    /// </summary>
    [Fact]
    public void TheTwoSlotsDoNotInterfere()
    {
        Assert.Equal(
            TrainingWorld.SecondaryTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("boss2", 7_406), secondTarget: true, addTarget: true));
        Assert.Equal(
            TrainingWorld.AddTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("party", 7_406), secondTarget: true, addTarget: true));
    }

    /// <summary>
    /// 只有真的出现 `party` 上的 DoT 才要小怪落点；否则世界多铺一格会改掉世界的动态。
    /// </summary>
    [Fact]
    public void ASequenceWithoutAnAddDotCastNeverAsksForTheAddSlot()
    {
        Assert.False(DirectWorldReplay.NeedsAddTarget(Sequence(("boss", 7_406), ("party", 7_409))));
        Assert.False(DirectWorldReplay.NeedsAddTarget(Sequence(("boss", 7_406), ("boss2", 3_560))));
        Assert.True(DirectWorldReplay.NeedsAddTarget(Sequence(("boss", 7_406), ("party", 3_560))));
    }

    /// <summary>
    /// **三个小怪各占一格，而不是全塞进第 0 格。** 60 份 parse 的小怪 DoT 窗口按 actor 集中度：
    /// 最强 1 个覆盖 83.6 %、前 2 个 96.7 %、前 3 个 100 %。只给一格时剩下 16.4 % 要么丢掉、
    /// 要么塞进同一格（add 之间互相合并，§5.2 第 6 条禁止）。
    /// </summary>
    [Fact]
    public void ThreeAddActorsLandInThreeDistinctSlots()
    {
        long[] actors = [301, 302, 303];
        Assert.Equal(
            TrainingWorld.AddTargetObjectIds[0],
            DirectWorldReplay.HostileTargetFor(Row("party", 7_406, 301), secondTarget: false, addTarget: true, addActors: actors));
        Assert.Equal(
            TrainingWorld.AddTargetObjectIds[1],
            DirectWorldReplay.HostileTargetFor(Row("party", 7_406, 302), secondTarget: false, addTarget: true, addActors: actors));
        Assert.Equal(
            TrainingWorld.AddTargetObjectIds[2],
            DirectWorldReplay.HostileTargetFor(Row("party", 3_560, 303), secondTarget: false, addTarget: true, addActors: actors));
    }

    /// <summary>
    /// 表外的小怪（该 parse 第 4 个及以后）仍落第 0 格——那是**已知残差**，由 `dot.offTarget`
    /// 如实报出来；但**主目标的施法绝不能被它的表吸走**。
    ///
    /// <para>
    /// **`party` 上的非 DoT 动作按 actor 路由到小怪格（2026-11-02 起）**：若这一支限制在
    /// DoT 族，实测让 m2s 的 `casts.strict` 从 0.9938 掉到 0.9215——那份日志在两个 boss
    /// 同时不可选中的 `[339900,392900)` 里有 **290 发 `16495` 的 `target=party`**，
    /// 全被送回主目标 7 而 7 当时不可选中，于是世界如实拒收。日志证明诗人打的是小怪，
    /// 所以错的是路由。`Row("party", 7_409, 301)` 因此现在期望**小怪格**，而 `boss` 上的
    /// 同名动作仍必须留在主目标——那一条才是这条用例真正的判据。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss()
    {
        long[] actors = [301, 302];
        Assert.Equal(
            TrainingWorld.AddTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("party", 7_406, 999), secondTarget: false, addTarget: true, addActors: actors));
        Assert.Equal(
            TrainingWorld.AddTargetObjectIds[0],
            DirectWorldReplay.HostileTargetFor(Row("party", 7_409, 301), secondTarget: false, addTarget: true, addActors: actors));
        Assert.Equal(
            TrainingWorld.MainTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("boss", 7_406, 301), secondTarget: false, addTarget: true, addActors: actors));
        Assert.Equal(
            TrainingWorld.MainTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("boss", 7_409, 301), secondTarget: false, addTarget: true, addActors: actors));

        // 负 targetID 的环境 AoE 哨兵归 `party` 但不是 actor：不许借小怪格。
        Assert.Equal(
            TrainingWorld.MainTargetObjectId,
            DirectWorldReplay.HostileTargetFor(Row("party", 7_409, -1), secondTarget: false, addTarget: true, addActors: actors));
    }

    private static FflogsReferenceSequence.ActionRow Row(string target, long id, long actorTarget = 0) => new()
    {
        T = 1_000,
        Id = id,
        Name = string.Empty,
        Kind = "gcd",
        Mapped = true,
        Target = target,
        ActorTarget = actorTarget,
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
            ReportId = "SYNTHADD",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = 20_000,
            Actions = [.. actions],
        };
    }
}
