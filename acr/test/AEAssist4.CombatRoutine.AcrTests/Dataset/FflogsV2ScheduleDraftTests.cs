using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>`fflogs-v2-schedule` 的骨架：单份 v2 数据集 → schema 3 草稿（副本轴只写事实，不含爆发时段）；不落对齐产物。</summary>
public class FflogsV2ScheduleDraftTests
{
    [Fact]
    public void GeneratesSchema3DraftFromBardCastGaps()
    {
        var dataset = Dataset(damageAtMs: null);
        var outPath = Path.Combine(Temp(), "draft.json");

        var file = FflogsV2ScheduleDraft.Generate(dataset, new FflogsV2ScheduleDraft.Options(
            "test-boss", outPath, LengthMs: 20_000));

        Assert.Equal(3, FightScheduleFile.CurrentSchemaVersion);
        Assert.Equal(20_000, file.LengthMs);
        Assert.Contains(file.Schedule.Segments, segment => segment.StartMs == 1_000 && segment.EndMs == 10_000);
        Assert.Contains(file.Unresolved, entry => entry.Id == "top20-consensus");
        Assert.Contains(file.Unresolved, entry => entry.Id == "target-data");
        Assert.Contains(file.Evidence, entry => entry.Kind == "fflogs");
        Assert.Equal("test-boss", FightScheduleFile.Load(outPath).Id);
    }

    [Fact]
    public void DamageInsideAGapRemovesThatDowntime()
    {
        var dataset = Dataset(damageAtMs: 5_000);
        var outPath = Path.Combine(Temp(), "draft.json");

        var file = FflogsV2ScheduleDraft.Generate(dataset, new FflogsV2ScheduleDraft.Options(
            "test-boss", outPath, LengthMs: 20_000));

        Assert.DoesNotContain(file.Schedule.Segments, segment => segment.StartMs <= 5_000 && 5_000 < segment.EndMs);
    }

    [Fact]
    public void RejectsADatasetWithNoGap()
    {
        var dataset = Dataset(damageAtMs: null, castGapMs: 1_000);
        var outPath = Path.Combine(Temp(), "draft.json");

        Assert.Throws<InvalidDataException>(() => FflogsV2ScheduleDraft.Generate(dataset, new FflogsV2ScheduleDraft.Options(
            "test-boss", outPath, LengthMs: 5_000)));
    }

    private static FflogsCachedDataset Dataset(long? damageAtMs, long castGapMs = 9_000)
    {
        const long start = 1_000_000;
        const int bard = 10;
        const int boss = 20;
        var events = new List<FflogsEvent>
        {
            Cast(bard, boss, start + 0),
            Cast(bard, boss, start + 1_000),
            Cast(bard, boss, start + 1_000 + castGapMs),
            Cast(bard, boss, start + 2_000 + castGapMs),
        };
        if (damageAtMs is { } damage)
        {
            events.Add(new FflogsEvent
            {
                Timestamp = start + damage,
                Type = FflogsEventType.Damage,
                SourceId = bard,
                TargetId = boss,
                Ability = new FflogsAbility { Guid = 16495, Name = "Burst Shot" },
                Amount = 1,
            });
        }

        events.Sort(static (left, right) => (left.Timestamp ?? 0).CompareTo(right.Timestamp ?? 0));
        return new FflogsCachedDataset(
            new FflogsDatasetMeta
            {
                ReportCode = "TestReport",
                FightId = 7,
                StartTime = start,
                DurationMs = 20_000,
                BardActorId = bard,
                EventCount = events.Count,
            },
            [new FflogsActor { Id = bard, GameId = 23, Name = "Bard", SubType = "Player" }],
            events);
    }

    private static FflogsEvent Cast(int source, int target, long timestamp) => new()
    {
        Timestamp = timestamp,
        Type = FflogsEventType.Cast,
        SourceId = source,
        TargetId = target,
        Ability = new FflogsAbility { Guid = 16495, Name = "Burst Shot" },
    };

    private static string Temp()
    {
        var path = Path.Combine(Path.GetTempPath(), "aeassist-v2-schedule", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
