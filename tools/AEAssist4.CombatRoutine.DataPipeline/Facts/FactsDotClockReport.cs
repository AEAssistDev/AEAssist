namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>DoT 全局时钟复核报告：每次 DoT 施加成一段，数它到下一次同状态施加 / removedebuff / 战斗结束之间的跳数。</summary>
public sealed record FactsDotClockReport(
    string Schema,
    int Version,
    string Corpus,
    int Parses,
    int Applications,
    IReadOnlyList<FactsDotClockSkippedParse> SkippedParses,
    IReadOnlyList<FactsDotClockStatus> Statuses,
    IReadOnlyList<FactsDotClockSegment> Segments,
    IReadOnlyDictionary<int, int> TickCountHistogram,
    IReadOnlyDictionary<long, int> FirstTickDelayHistogram,
    int UniqueTickTimestamps,
    int SharedTickTimestamps,
    double SharedTickRatio,
    int FirstTickDelayDistinct,
    IReadOnlyList<FactsDotClockCounterexample> Counterexamples,
    string Conclusion,
    string ConclusionBasis);

/// <summary>一个 DoT 状态在本次复核的 parse 里的汇总。</summary>
public sealed record FactsDotClockStatus(uint Status, string Name, int Applications, int Ticks);

/// <summary>一次施加 / 刷新切出的段。</summary>
public sealed record FactsDotClockSegment(
    string Report,
    int Fight,
    ulong Target,
    uint Status,
    long StartMs,
    long EndMs,
    string EndedBy,
    int Ticks,
    long? FirstTickDelayMs);

/// <summary>反例：与「全局 3 秒钟」不相容的一段。</summary>
public sealed record FactsDotClockCounterexample(
    string Report,
    int Fight,
    ulong Target,
    uint Status,
    long StartMs,
    string Reason);

/// <summary>整场被跳过的 parse（已知 rank 18：诗人 actor 在 events 里 0 条 cast）。</summary>
public sealed record FactsDotClockSkippedParse(string Report, int Fight, string Reason);
