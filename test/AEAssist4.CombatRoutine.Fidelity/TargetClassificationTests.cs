using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 参考序列的 target 分类（`FflogsSequenceImporter.ClassifyTarget`）。
//
// 存在的理由：计划 §5.6 把"日志的 `party` 分不出第二 boss 与小怪"记成双目标重放的前置问题。
// 实测 m2s 21 份 parse 的 8303 次施法里，**另一个 boss 占 27.7 %**（众数 boss 43.3 %、
// 环境/NPC 23.9 %、自施 5.1 %），而 `actors.json` 里本来就带 `subType == "Boss"`。
// 也就是说那个"前置问题"在数据层面根本不存在——缺的只是把这份清单接进分类器。
//
// 这一组测试钉的是**分类器本身**（含 null 回退），不是"下游有没有用它"；
// 到重放侧真的按 boss2 选目标之前，它不改变任何已冻结的读数。
public sealed class TargetClassificationTests
{
    private static readonly int Bard = (int)JobIds.Current.Actor("targetClassification", "bard");
    private static readonly int ModeBoss = (int)JobIds.Current.Actor("targetClassification", "modeBoss");
    private static readonly int SecondBoss = (int)JobIds.Current.Actor("targetClassification", "secondBoss");
    private static readonly int Add = (int)JobIds.Current.Actor("targetClassification", "add");

    private static readonly HashSet<long> Bosses = [ModeBoss, SecondBoss];

    // 第二个 boss 必须与"众数 boss"和"普通小怪"都分开。只把 party 拆成 boss2 而不拆 add，
    // 是因为 actors.json 的 NPC 同时装着"Watery Grave 这类小怪"和"Environment"（负 targetID 的
    // AoE 落点），没有可靠判据能分开——不猜。
    [Fact]
    public void TheSecondBossIsNotConflatedWithAnAdd()
    {
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, Bosses));
        Assert.Equal("boss2", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, Bosses));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(Add, Bard, ModeBoss, Bosses));
    }

    // 自施与无目标事件优先于 boss 判定：诗人自己也可能出现在 Boss 清单里（实测有 Boss 表含
    // 玩家 actor 的报告），那时不能把他自己记成 boss2。
    [Fact]
    public void SelfAndNoTargetWinOverEveryBossBucket()
    {
        var withBardAsBoss = new HashSet<long> { Bard, SecondBoss };
        Assert.Equal("self", FflogsSequenceImporter.ClassifyTarget(Bard, Bard, ModeBoss, withBardAsBoss));
        Assert.Equal("none", FflogsSequenceImporter.ClassifyTarget(0, Bard, ModeBoss, Bosses));
        Assert.Equal("none", FflogsSequenceImporter.ClassifyTarget(null, Bard, ModeBoss, Bosses));
    }

    // 负 targetID 是 FFLogs 表示"这一发没有单一目标"的哨兵（实测全是 AoE：死亡箭雨 / Ladonsbite /
    // Shadowbite / Apex Arrow …，actors.json 里是 `id=-1 name=Environment`）。
    // 它既不是 boss 也不是 boss2，硬塞进某个 boss 会让方向完全错。
    [Fact]
    public void TheEnvironmentSentinelStaysParty()
    {
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(-1, Bard, ModeBoss, Bosses));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(-42, Bard, ModeBoss, Bosses));
    }

    // **没有 actor 表时必须退回旧的四档**，不能把"我没看到清单"当成"没有第二个 boss"。
    // 这条是这次改动的安全性保证：草稿通道与旧调用方传 null，行为与改动前逐位相同。
    [Fact]
    public void WithoutAnActorTableTheOldFourBucketsSurvive()
    {
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, null));
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss));
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, null));
    }

    // 空集 ≠ null：空集是"看过了，这份报告里没有 Boss"，此时所有非众数敌对目标都该归 party。
    [Fact]
    public void AnEmptyActorTableIsNotTheSameAsAMissingOne()
    {
        var empty = new HashSet<long>();
        Assert.Equal("party", FflogsSequenceImporter.ClassifyTarget(SecondBoss, Bard, ModeBoss, empty));
        // 众数 boss 仍然认得出来——它由 `bossActorId` 决定，不依赖 actor 表。
        Assert.Equal("boss", FflogsSequenceImporter.ClassifyTarget(ModeBoss, Bard, ModeBoss, empty));
    }
}
