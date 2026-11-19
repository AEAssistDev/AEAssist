using System.Numerics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 把运气（鹰眼 / 诗心）变成显式脚本输入之后的两条收口。
//
// 三条不变式，任何一条破了都算失败：
//   1. 没有脚本 = 与引入脚本之前逐位相同（下面钉的是引入脚本之前的那组数）；
//   2. 脚本存在时，两个接缝各自只按脚本判（脚本是唯一来源，不会与 `ProcPermille` 采样双触发）；
//   3. 越界（脚本比实际跳数/歌数短）按"不给"处理，不抛、不偷偷退回概率采样。
//
// 断言全部走可观测读数（威力账、灵魂之声、动作能不能提交），不反射世界的私有状态。
public class ProcScriptTests
{
    private const uint BurstShot = 16495;
    private const uint RefulgentArrow = 7409;
    private const uint EmpyrealArrow = 3558;
    private const uint PitchPerfect = 7404;
    private const uint WanderersMinuetAction = 3559;
    private const uint MagesBalladAction = 114;

    [Fact]
    public void AbsentScriptKeepsThePreScriptBaseline()
    {
        // 30 秒、放浪神歌、诗心满 3 层就交 Pitch Perfect、九天连箭按复唱交、其余 Burst Shot。
        // 下面这些数是引入 `SimulatedProcScript` 之前用这段代码跑出来的（引入脚本之前的基线）：
        // 缺省脚本时它们必须逐位不变——这是"既有 1 160 条测试与历史读数不失效"的硬保证。
        var absent = RunThirtySecondEpisode();
        Assert.Equal(4240d, absent.TotalPotency);
        Assert.Equal(4358.719999999999d, absent.TotalExpectedDamage);
        Assert.Equal(4328L, absent.TotalDamageDealt);
        Assert.Equal(1080d, absent.PotencyByAction.GetValueOrDefault(PitchPerfect));
        Assert.Equal(0d, absent.PostResurrectionPotency);
        Assert.Equal(0, absent.PostResurrectionGcds);
        Assert.Equal(0, absent.LastResurrectionAtMs);

        // `Empty` 与"没声明"同义：两个接缝都空 → 内置节拍。兼容性保证的另一半。
        var empty = RunThirtySecondEpisode(SimulatedProcScript.Empty);
        Assert.Equal(absent.TotalPotency, empty.TotalPotency);
        Assert.Equal(absent.TotalExpectedDamage, empty.TotalExpectedDamage);
        Assert.Equal(absent.TotalDamageDealt, empty.TotalDamageDealt);
        Assert.Equal(absent.Repertoire, empty.Repertoire);
        Assert.Equal(absent.SoulVoice, empty.SoulVoice);
    }

    [Fact]
    public void HawksEyeFollowsTheWeaponUseScript()
    {
        // 只脚本化鹰眼：脚本里只有"第 3 次武器技能之后给一次"。诗心接缝留空 → 仍走内置节拍（本场没歌，不参与）。
        var gate = Build(new SimulatedProcScript(hawksEyeAfterWeaponUse: [3]));

        Assert.True(Use(gate, BurstShot));           // 武器技能 #1
        gate.Advance(2_600);
        Assert.False(Use(gate, RefulgentArrow));     // 第一发之后没有鹰眼：前提不满足
        Assert.True(Use(gate, BurstShot));           // 武器技能 #2
        gate.Advance(2_600);
        Assert.False(Use(gate, RefulgentArrow));     // 第二发之后仍然没有
        Assert.True(Use(gate, BurstShot));           // 武器技能 #3 → 脚本在这一发之后给鹰眼
        gate.Advance(2_600);
        Assert.True(Use(gate, RefulgentArrow));      // #4 消耗它

        // 30 秒里这条节拍只支撑一发辉煌箭：之后继续打 Burst Shot 也不会再出鹰眼
        // （如果退化成"每第 3 次 Burst Shot"，30 秒能打出好几发，这条断言就会红）。
        var episode = Build(new SimulatedProcScript(hawksEyeAfterWeaponUse: [3]));
        for (var elapsed = 0; elapsed < 30_000; elapsed += 100)
        {
            if (episode.IsReady(RefulgentArrow))
                Use(episode, RefulgentArrow);
            else if (episode.IsReady(BurstShot))
                Use(episode, BurstShot);
            episode.Advance(100);
        }

        Assert.Equal(1, episode.UsedActionCount(RefulgentArrow));
        Assert.Equal(280d, episode.PotencyByAction.GetValueOrDefault(RefulgentArrow));
    }

    [Fact]
    public void RepertoireFollowsTheSongScript()
    {
        // 第 1 首（军神，上限 4 层）：30 秒 = 10 跳，脚本只声明前 4 跳，命中第 1/2/4 跳 → 3 层。
        // 第 2 首（贤者）：前两跳不给、第三跳给。歌序号按唱歌计，逐跳下标随换歌归零。
        var script = new SimulatedProcScript(repertoirePerSong:
        [
            new[] { true, true, false, true },
            new[] { false, false, true }
        ]);
        var world = Build(script, BardSong.ArmysPaeon);

        world.Advance(30_000);
        Assert.Equal(3, world.Repertoire);
        Assert.Equal(15, world.SoulVoice);           // Soul Voice 特性：每获得 1 层 +5

        Assert.True(Use(world, MagesBalladAction));        // 换歌 = 第 2 首
        Assert.Equal(0, world.Repertoire);           // 换歌清诗心（既有规则）
        world.Advance(9_000);                        // 3 跳；只有第 3 跳被脚本命中
        Assert.Equal(20, world.SoulVoice);           // 贤者不加层，但"获得诗心"照样 +5
        Assert.Equal(0, world.Repertoire);
    }

    [Fact]
    public void ScriptShorterThanTheTickStreamGrantsNothingExtra()
    {
        // 军神 30 秒有 10 跳；脚本只写 1 跳 → 只给 1 层，其余越界一律不给，且不抛。
        var one = Build(new SimulatedProcScript(repertoirePerSong: [new[] { true }]), BardSong.ArmysPaeon);
        one.Advance(30_000);
        Assert.Equal(1, one.Repertoire);
        Assert.Equal(5, one.SoulVoice);

        // 空的内层数组 = 这首歌一跳都不给（脚本仍在，所以不退化成内置 4/5 节拍）。
        var none = Build(new SimulatedProcScript(repertoirePerSong: [Array.Empty<bool>()]), BardSong.ArmysPaeon);
        none.Advance(30_000);
        Assert.Equal(0, none.Repertoire);
        Assert.Equal(0, none.SoulVoice);

        // 歌下标越界：脚本只有第 1 首，但已经在唱第 2 首。
        var secondSong = Build(new SimulatedProcScript(repertoirePerSong: [new[] { true, true }]), BardSong.ArmysPaeon);
        Assert.True(Use(secondSong, MagesBalladAction));
        secondSong.Advance(30_000);
        Assert.Equal(0, secondSong.SoulVoice);
        Assert.Equal(0, secondSong.Repertoire);
    }

    [Fact]
    public void ProcScriptFileLoadsStrictJsonAndRejectsBadFields()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"proc-script-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {"hawksEyeAfterWeaponUse":[3,7],"repertoirePerSong":[[true,false,true],[true]]}
                """);
            var script = ProcScriptFile.Load(path);

            Assert.Equal(new[] { 3, 7 }, script.HawksEyeAfterWeaponUse.Order());
            Assert.Equal(2, script.RepertoirePerSong.Count);
            Assert.Equal(3, script.RepertoirePerSong[0].Count);
            Assert.True(script.RepertoirePerSong[0][0]);
            Assert.False(script.RepertoirePerSong[0][1]);
            Assert.True(script.RepertoirePerSong[0][2]);
            Assert.Single(script.RepertoirePerSong[1]);
            Assert.Equal(5, script.ScriptedGrantCount);   // 2 个鹰眼序号 + 3 个 true

            // 读盘得到的那份脚本与手写构造的同一份驱动同一个判决：同一场 30 秒，诗心与灵魂之声逐位相同。
            // （第 1 首 3 跳里 2 个 true → 2 层 / 10 点灵魂之声；鹰眼序号这 30 秒里没有武器技能，不参与。）
            var loaded = Build(script, BardSong.ArmysPaeon);
            var built = Build(
                new SimulatedProcScript([3, 7], new[] { new[] { true, false, true }, new[] { true } }),
                BardSong.ArmysPaeon);
            loaded.Advance(30_000);
            built.Advance(30_000);
            Assert.Equal(2, loaded.Repertoire);
            Assert.Equal(built.Repertoire, loaded.Repertoire);
            Assert.Equal(built.SoulVoice, loaded.SoulVoice);
        }
        finally
        {
            File.Delete(path);
        }

        // 坏字段：消息必须点名出错的那个字段（不是笼统的"解析失败"）。
        var badPath = Path.Combine(AppContext.BaseDirectory, $"proc-script-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(badPath, """{"hawksEyeAfterWeaponUse":[0]}""");
            var exception = Assert.Throws<InvalidDataException>(() => ProcScriptFile.Load(badPath));
            Assert.Contains("hawksEyeAfterWeaponUse", exception.Message);

            File.WriteAllText(badPath, """{"repertoirePerSong":[[true,1]]}""");
            exception = Assert.Throws<InvalidDataException>(() => ProcScriptFile.Load(badPath));
            Assert.Contains("repertoirePerSong", exception.Message);
        }
        finally
        {
            File.Delete(badPath);
        }
    }

    [Fact]
    public void ProcScriptFileWriteRoundTripsBothSeams()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "proc.json");
        // 序号故意乱序：集合无序，写出必须定序，读回才是同一份运气。
        var script = new SimulatedProcScript(
            hawksEyeAfterWeaponUse: [7, 3],
            repertoirePerSong: [new[] { true, false, true }, new[] { true, true }]);

        ProcScriptFile.Write(path, script);
        var loaded = ProcScriptFile.Load(path);

        Assert.Equal(new[] { 3, 7 }, loaded.HawksEyeAfterWeaponUse.Order());
        Assert.Equal(2, loaded.RepertoirePerSong.Count);
        Assert.Equal(new[] { true, false, true }, loaded.RepertoirePerSong[0]);
        Assert.Equal(new[] { true, true }, loaded.RepertoirePerSong[1]);
        Assert.Equal(script.ScriptedGrantCount, loaded.ScriptedGrantCount);
        Assert.Equal(script.HawksEyeEvidence, loaded.HawksEyeEvidence);

        var again = Path.Combine(directory.Path, "again.json");
        ProcScriptFile.Write(again, script);
        Assert.Equal(File.ReadAllText(path), File.ReadAllText(again));
    }

    [Fact]
    public void ProcScriptFileWriteRefusesChannelsItCannotCarry()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "proc.json");

        var perAction = new SimulatedProcScript(
            hawksEyeAfterActionUse: new Dictionary<uint, IReadOnlySet<int>> { [BurstShot] = new HashSet<int> { 1 } });
        Assert.Throws<InvalidOperationException>(() => ProcScriptFile.Write(path, perAction));
        Assert.False(File.Exists(path));

        var observed = new SimulatedProcScript([3], hawksEyeEvidence: SimulatedProcEvidence.GrantObserved);
        Assert.Throws<InvalidOperationException>(() => ProcScriptFile.Write(path, observed));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void PerParseScriptNameIsSharedByWriterAndReader()
    {
        Assert.Equal("GMVC9JRTn4Ndj2vW-f5.json", ProcScriptFile.FileNameFor("GMVC9JRTn4Ndj2vW", 5));
        Assert.Equal("NaT62zC4jtAGnYrh-f1.json", ProcScriptFile.FileNameFor("NaT62zC4jtAGnYrh", 1));
    }

    [Fact]
    public void ResolveBenchmarkProcScriptModeDistinguishesDirectoryFromFile()
    {
        using var directory = new TemporaryDirectory();
        Assert.Equal(BenchmarkProcScriptMode.Directory,
            ProcScriptLoader.ResolveBenchmarkProcScriptMode(directory.Path, out var dirPath));
        Assert.Equal(directory.Path, dirPath);

        Assert.Equal(BenchmarkProcScriptMode.File,
            ProcScriptLoader.ResolveBenchmarkProcScriptMode("one.json", out var filePath));
        Assert.Equal("one.json", filePath);

        Assert.Equal(BenchmarkProcScriptMode.Derived,
            ProcScriptLoader.ResolveBenchmarkProcScriptMode(null, out _));
        Assert.Equal(BenchmarkProcScriptMode.Derived,
            ProcScriptLoader.ResolveBenchmarkProcScriptMode("derived", out _));
        Assert.Equal(BenchmarkProcScriptMode.Off,
            ProcScriptLoader.ResolveBenchmarkProcScriptMode("off", out _));
    }

    [Fact]
    public void LoadForParseUsesItsOwnScriptAndFailsLoudlyWhenMissing()
    {
        using var directory = new TemporaryDirectory();
        var parse = new FflogsReferenceSequence { ReportId = "ABC", FightId = 7 };
        var written = new SimulatedProcScript(
            hawksEyeAfterWeaponUse: [5, 2],
            repertoirePerSong: [new[] { true, false }]);
        ProcScriptFile.Write(
            Path.Combine(directory.Path, ProcScriptFile.FileNameFor("ABC", 7)), written);

        var loaded = ProcScriptLoader.LoadForParse(directory.Path, parse);
        Assert.Equal(new[] { 2, 5 }, loaded.HawksEyeAfterWeaponUse.Order());

        var missing = new FflogsReferenceSequence { ReportId = "OTHER", FightId = 3 };
        var error = Assert.Throws<FileNotFoundException>(
            () => ProcScriptLoader.LoadForParse(directory.Path, missing));
        Assert.Contains("OTHER-f3.json", error.Message);
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // 与 `TrainingWorld.Create` 同一条跑道（满级、裸装面板、诗人全套声明），但可选装一首歌、
    // 可选声明运气脚本。脚本为 null 时不调用 `DeclareProcScript`——"缺省"要真的是缺省。
    private static SimulatedCombatWorld Build(SimulatedProcScript? script = null, BardSong? song = null)
    {
        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(100);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        world.DeclareRange([.. SimulatedActionSpecs.BardDefaults]);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        world.DeclareDamageModifiers([.. SimulatedActionSpecs.BardDamageModifiers]);
        world.DeclareRateModifiers([.. SimulatedActionSpecs.BardRateModifiers]);
        world.DeclarePotencyScalings([.. SimulatedActionSpecs.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. SimulatedActionSpecs.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. SimulatedActionSpecs.BardHitScalings]);
        world.SetEntities([Dummy(7)]);
        world.SetGauge(song is { } active
            ? new JobGaugePayload(JobGaugeKind.Bard, 1,
                new BardGauge(active, 45_000, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None))
            : new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        if (script is not null)
            world.DeclareProcScript(script);
        return world;
    }

    // 30 秒固定跑道：唱放浪神歌 → 有 Perfect Pitch 档数就交、九天连箭按复唱交、其余 Burst Shot。
    private static SimulatedCombatWorld RunThirtySecondEpisode(SimulatedProcScript? script = null)
    {
        var world = Build(script);
        Assert.True(Use(world, WanderersMinuetAction));
        for (var elapsed = 0; elapsed < 30_000; elapsed += 100)
        {
            if (world.IsReady(PitchPerfect) && world.Repertoire >= 3)
                Use(world, PitchPerfect);
            if (world.IsReady(EmpyrealArrow))
                Use(world, EmpyrealArrow);
            if (world.IsReady(BurstShot))
                Use(world, BurstShot);
            world.Advance(100);
        }

        return world;
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded;

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
