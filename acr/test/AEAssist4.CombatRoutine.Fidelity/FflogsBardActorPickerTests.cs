using AEAssist4.BardAI.Trainer;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 诗人 actor 的自动识别：**两种站点形状**必须都认，且永远不猜。
//
// 存在的理由是一个真缺陷（2026-11-19）：`ResolveBardActor` 只按 `subType == "Player"` 筛人，
// 再按 `gameID == 23` 认职业。国服报告的 `subType` 是**职业名**（`Bard` / `Summoner` …），
// `type` 才是 `Player`，于是国服报告在不传 `--actor` 的路径上恒报
// `Cannot pick the bard actor automatically (0 match job 23)`，而报错里那句 `Players:` 还是空的。
// 症状是"必须手工查每个报告的 actor id"，代价是恢复参考集时 60 份报告要逐份补参数。
//
// 这里钉三件事：国服形状能认、国际服形状仍能认、两个诗人仍然拒绝猜。
public sealed class FflogsBardActorPickerTests
{
    // 国服形状：type = Player，subType = 职业名，gameID = 1_000_000 + actor id（不是职业 id）。
    [Fact]
    public void AChineseReportIsResolvedByTheJobNameInSubType()
    {
        var actors = new List<FflogsActor>
        {
            new() { Id = 7, GameId = 1_000_007, Name = "诗人甲", SubType = "Bard", Type = "Player" },
            new() { Id = 12, GameId = 19_000_012, Name = "Boss", SubType = "Boss", Type = "NPC" },
        };

        Assert.Equal(7, FflogsBardActorPicker.Pick(actors, null));
    }

    // 国际服 / 合成数据形状：subType = Player，职业 id 放 gameID。
    [Fact]
    public void AGlobalReportIsResolvedByTheJobIdInGameId()
    {
        var actors = new List<FflogsActor>
        {
            new() { Id = 3, GameId = 23, Name = "Test Bard", SubType = "Player", Type = "Player" },
        };

        Assert.Equal(3, FflogsBardActorPicker.Pick(actors, null));
    }

    // 旧缓存里没有 `type` 字段：靠 subType 的职业名仍要认得出（否则恢复旧数据要重下）。
    [Fact]
    public void AChineseActorWithoutTypeStillResolvesByJobName()
    {
        var actors = new List<FflogsActor>
        {
            new() { Id = 177, GameId = 1_000_177, Name = "勒布朗詹姆斯", SubType = "Bard" },
        };

        Assert.Equal(177, FflogsBardActorPicker.Pick(actors, null));
    }

    // 两个诗人（同名前科或双诗人队）必须拒绝猜，并把人列出来——猜错等于分析错人。
    [Fact]
    public void TwoBardsAreRefusedInsteadOfGuessed()
    {
        var actors = new List<FflogsActor>
        {
            new() { Id = 2, GameId = 1_000_002, Name = "林延康", SubType = "Bard", Type = "Player" },
            new() { Id = 10, GameId = 1_000_010, Name = "林延康", SubType = "Bard", Type = "Player" },
        };

        var error = Assert.Throws<ArgumentException>(() => FflogsBardActorPicker.Pick(actors, null));
        Assert.Contains("Cannot pick the bard actor automatically (2 match", error.Message, StringComparison.Ordinal);
        Assert.Contains("2:林延康", error.Message, StringComparison.Ordinal);
        Assert.Contains("10:林延康", error.Message, StringComparison.Ordinal);
    }

    // 显式 `--actor` 优先且必须真的在报告里：不在就抛，不静默回落到自动挑。
    [Fact]
    public void AnExplicitActorWinsAndAnUnknownOneThrows()
    {
        var actors = new List<FflogsActor>
        {
            new() { Id = 7, GameId = 1_000_007, Name = "诗人甲", SubType = "Bard", Type = "Player" },
            new() { Id = 9, GameId = 1_000_009, Name = "诗人乙", SubType = "Bard", Type = "Player" },
        };

        Assert.Equal(9, FflogsBardActorPicker.Pick(actors, 9));
        var error = Assert.Throws<ArgumentException>(() => FflogsBardActorPicker.Pick(actors, 99));
        Assert.Contains("actor id 99 is not in this report", error.Message, StringComparison.Ordinal);
    }
}
