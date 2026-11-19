using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Training;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 世界侧的接线门禁：`eval scenario` 的学生世界必须拿到与参考侧同一份**绑定后**的轴。
//
// 这条断过一次而没人看见，原因是所有既有测试都铺 `FightSchedule.Free`——那条轴没有目标表，
// 绑定与不绑定逐位相同。只有带目标表的副本（这里用 `m2s`：19287 red-hot / 19288 deep-blue）
// 才能暴露"轴算出了 bound 却把未绑定的那份交出去"：训练跑道的实体 DataId 全是 1，
// 未绑定的轴按 DataId 找不到任何实体，世界于是自己新建一颗（`BindOrCreateTimelineTarget`
// 的 `NextTimelineObjectId`，从 0x4000_0000 起），那颗幽灵目标全程可打，学生侧 R 因此被抬高。
//
// 断言分三层，缺一层都留着"读数说绑上了、世界其实没绑"的空子：
//   1. 尺子本身：目标表带 `ObjectId`，且按 DataId 落到主目标 / 第二 boss 的实体 id 上。
//   2. 学生世界：与参考侧同形状的世界（同一份轴 + 同一批开关 + 同一步长）敌对实体集合逐项相同。
//   3. 落点：轴里每个目标的 `ObjectId` 在学生世界里真的是同一颗实体。
public class ScenarioWorldBindingTests
{
    // 与命令行 `--allow-research` 同一个开关（`TrainingWorld.Create` 的门）。
    static ScenarioWorldBindingTests() => TrainingWorld.Configure(allowResearch: true);

    // 只推进到目标已经存在的一小段：绑定发生在目标第一次"在场"的那一帧，30 秒足够覆盖
    // m2s 的两颗目标（`spawnMs: 0`），也够让 AoE 与敌对列表走到正常状态。
    private const long ProbeDurationMs = 30_000;

    private static string SequencesPath => Path.Combine(
        RepositoryRoot.ArtifactParent,
        "artifacts",
        "fflogs",
        ScenarioConstants.HeldOutSet,
        FflogsSequenceImporter.SequencesFileName);

    [Fact]
    public void TheStudentWorldGetsTheSameBoundTimelineTargetsAsTheReferenceSide()
    {
        if (!File.Exists(SequencesPath))
        {
            Console.WriteLine($"skipped: '{SequencesPath}' is absent (artifacts/ is gitignored; run fflogs-v2-import first).");
            return;
        }

        var schedulePath = Path.Combine(TrainingWorld.SchedulesDirectory, "m2s.json");
        Assert.True(File.Exists(schedulePath), $"'{schedulePath}' is missing");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

        // 参考序列里 m2s 的 rank 1。尺子必须用**完整** parse 绑：`SecondTarget` 这类判据是"这条 parse
        // 有没有打在第二 boss 上"，截短施法序列会把它们判反，测出来的就不是生产那份 landscape 了。
        var full = FflogsSequenceImporter.ReadSequences(SequencesPath)
            .OrderBy(static row => row.Rank)
            .First();
        var landscape = ScenarioLandscape.Bind(
            full, "m2s", FightSchedules.Resolve("m2s"), schedulePath, scheduleHash: null);

        // 只把**跑多久**截到 30 秒（目标 `spawnMs: 0`，绑定在第一帧就发生）。轴、相位、
        // 第二 boss / 小怪开关全部来自完整 parse，与 `eval scenario` 用的是同一份。
        var parse = full with
        {
            DurationMs = ProbeDurationMs,
            Actions = [.. full.Actions.Where(static row => row.T < ProbeDurationMs)],
        };

        // 1. 尺子自己：两目标副本的轴必须真的绑到跑道的两颗实体上。
        Assert.True(landscape.SecondTarget, "the m2s rank-1 parse has no second boss, so two-target binding is untested");
        Assert.True(landscape.TimelineTargetsBound, "ScenarioLandscape reports unbound targets");
        var bound = landscape.Schedule.Timeline.Targets.ToDictionary(static target => target.DataId, static target => target.ObjectId);
        Assert.Equal(TrainingWorld.MainTargetObjectId, bound[19287u]);
        Assert.Equal(TrainingWorld.SecondaryTargetObjectId, bound[19288u]);

        // 2. 学生世界（`ScenarioRunner` 真正用的那条路），经 `inspect` 拿到世界本体。
        SimulatedCombatWorld? student = null;
        var reading = ScenarioRunner.Run(
            parse,
            ScenarioConstants.HeldOutSet,
            inspect: host => student = host.World,
            landscape: landscape,
            windowMs: ProbeDurationMs);

        Assert.Null(reading.Error);
        Assert.NotNull(student);
        Assert.True(reading.TimelineTargetsBound, "the student reading does not report bound targets");

        // 参考侧的世界形状：`DirectWorldReplay.Run` 就是拿同一份绑定后的轴、同一批开关铺世界，
        // 再按同一个步长推进。这里只比实体身份与目标落点，不碰伤害账。
        var reference = BuildReferenceSideWorld(landscape, parse.DurationMs);

        Assert.Empty(HostileObjectIds(reference).Except(HostileObjectIds(student!)));
        Assert.Empty(HostileObjectIds(student!).Except(HostileObjectIds(reference)));

        var expected = TargetShape(reference);
        var actual = TargetShape(student!);
        Assert.Equal(expected.Length, actual.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].Id, actual[index].Id);
            Assert.Equal(expected[index].ObjectId, actual[index].ObjectId);
            Assert.Equal(expected[index].IsPresent, actual[index].IsPresent);
            Assert.Equal(expected[index].IsDead, actual[index].IsDead);
        }

        // 3. 落点：轴里声明的 `ObjectId` 在学生世界里必须存在。
        // 绑定没生效时世界会新建 0x4000_0000 以上的实体，与上面那条集合相等一起把幽灵目标挡在门外。
        foreach (var target in landscape.Schedule.Timeline.Targets)
        {
            Assert.True(
                student!.TryGetEntity(target.ObjectId, out _),
                $"timeline target '{target.Id}' binds to ObjectId {target.ObjectId}, which is not an entity in the student world");
        }
    }

    // 参考侧铺世界的同款步骤（`ScenarioRunner.ReferenceReading` → `DirectWorldReplay.Run`）：
    // 同一份轴、同样的 secondTarget/addTarget/addSlots 开关、同样的 10 ms 步长。
    private static SimulatedCombatWorld BuildReferenceSideWorld(ScenarioLandscape landscape, long durationMs)
    {
        var world = TrainingWorld.Create(
            pullReady: true,
            secondTarget: landscape.SecondTarget,
            addTarget: landscape.AddTarget,
            addSlots: landscape.AddActors.Count);
        world.SetSchedule(landscape.Schedule);
        world.EnableStatusTimeline();
        world.SetDotTickPhase(landscape.DotPhaseMs);
        for (long elapsed = 0; elapsed < durationMs; elapsed += ScenarioConstants.StepMs)
            world.Advance(ScenarioConstants.StepMs);
        return world;
    }

    // 默认敌对列表 = 当前在场、敌对、未死（`SimulatedCombatWorld.EnemyList.cs`）；排序后比较集合。
    private static List<ulong> HostileObjectIds(SimulatedCombatWorld world)
    {
        var buffer = new EnemyListEntry[SimulatedCombatWorld.EnemyListCapacity];
        Assert.True(world.TryCopyEnemyList(buffer, out var count));
        var ids = new List<ulong>(count);
        for (var index = 0; index < count; index++)
            ids.Add(buffer[index].ObjectId);
        ids.Sort();
        return ids;
    }

    // 时间轴目标的身份与在场状态：位置/血量这些会随伤害变化的东西不进来。
    private static (string Id, ulong ObjectId, bool IsPresent, bool IsDead)[] TargetShape(SimulatedCombatWorld world)
    {
        var targets = world.TimelineTargets;
        var shape = new (string Id, ulong ObjectId, bool IsPresent, bool IsDead)[targets.Length];
        for (var index = 0; index < targets.Length; index++)
        {
            var target = targets[index];
            shape[index] = (target.Id, target.ObjectId, target.IsPresent, target.IsDead);
        }

        return shape;
    }
}
