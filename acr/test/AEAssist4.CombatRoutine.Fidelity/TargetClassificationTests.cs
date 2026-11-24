using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 参考序列的 target 分类（`FflogsSequenceImporter.ClassifyTarget`）：按 `actors.json` 的 `subType == "Boss"`
// 把 `party` 分成 boss / boss2 / add；只钉分类器本身（含 null 回退），不碰重放侧。
public sealed class TargetClassificationTests
{
    private static readonly int Bard = (int)JobIds.Current.Actor("targetClassification", "bard");
    private static readonly int ModeBoss = (int)JobIds.Current.Actor("targetClassification", "modeBoss");
    private static readonly int SecondBoss = (int)JobIds.Current.Actor("targetClassification", "secondBoss");
    private static readonly int Add = (int)JobIds.Current.Actor("targetClassification", "add");

    private static readonly HashSet<long> Bosses = [ModeBoss, SecondBoss];

    // 第二个 boss 必须与众数 boss、普通小怪都分开；`actors.json` 的 NPC 里混着小怪与负 targetID 的
    // Environment，没有可靠判据分 add——不猜。
    [Fact]
    public void TheSecondBossIsNotConflatedWithAnAdd()
    {
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, Bosses));
        Assert.Equal("boss2", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, Bosses));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(Add, Bard, ModeBoss, Bosses));
    }

    // 自施与无目标事件优先于 boss 判定：Boss 表也可能含玩家 actor。
    [Fact]
    public void SelfAndNoTargetWinOverEveryBossBucket()
    {
        var withBardAsBoss = new HashSet<long> { Bard, SecondBoss };
        Assert.Equal("self", FflogsSequenceImporter.ClassifyTarget(Bard, Bard, ModeBoss, withBardAsBoss));
        Assert.Equal("none", FflogsSequenceImporter.ClassifyTarget(0, Bard, ModeBoss, Bosses));
        Assert.Equal("none", FflogsSequenceImporter.ClassifyTarget(null, Bard, ModeBoss, Bosses));
    }

    // 负 targetID 是「这一发没有单一目标」的哨兵（全是 AoE），既不是 boss 也不是 boss2。
    [Fact]
    public void TheEnvironmentSentinelStaysParty()
    {
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(-1, Bard, ModeBoss, Bosses));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(-42, Bard, ModeBoss, Bosses));
    }

    // 没有 actor 表时退回旧的四档：null 不能被当成「没有第二个 boss」。
    [Fact]
    public void WithoutAnActorTableTheOldFourBucketsSurvive()
    {
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, null));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss));
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, null));
    }

    // 空集 ≠ null：空集是「看过了、这份报告里没有 Boss」，非众数敌对目标归 party。
    [Fact]
    public void AnEmptyActorTableIsNotTheSameAsAMissingOne()
    {
        var empty = new HashSet<long>();
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, empty));
        // 众数 boss 仍然认得出来——它由 `bossActorId` 决定，不依赖 actor 表。
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, empty));
    }
}
