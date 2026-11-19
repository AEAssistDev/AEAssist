using System.Diagnostics;
using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 分项计时（纯诊断）：把一次 <c>eval scenario</c> 的墙钟拆成参考侧重放 / 世界铺装 /
/// 学生侧推进 / 读数汇总几段，另附 GC 次数与分配字节。
///
/// <para>
/// 只在环境变量 <c>AEASSIST_PERF=1</c> 时启用；关着时每个计时点只多一次静态布尔判断，
/// 不改任何读数、不参与决策、不影响报告内容——报告里一个字段都不会因为它而不同。
/// </para>
/// <para>
/// 存在的理由：优化之前必须先知道钱花在哪一段。没有这张表就动代码，改的是最容易改的那段，
/// 不是最贵的那段。
/// </para>
/// </summary>
internal static class ScenarioTiming
{
    private const string Switch = "AEASSIST_PERF";

    private static readonly bool On =
        string.Equals(Environment.GetEnvironmentVariable(Switch), "1", StringComparison.Ordinal);

    private static readonly Dictionary<string, long> Ticks = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> Hits = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, long> Counters = new(StringComparer.Ordinal);
    // 副本级并行后 `Since` / `Add` / `Count` 会被多个副本线程同时调用：字典不是线程安全的，
    // 不加锁会丢计数、甚至把内部状态写坏（读出来的阶段表看着正常，数字是错的）。
    // 只在计时的三个入口上加锁——关掉时这些方法一行都不进门（先判 `On`）。
    private static readonly Lock Gate = new();

    /// <summary>是否启用分项计时。</summary>
    public static bool Enabled => On;

    /// <summary>
    /// 阶段表是"各副本 CPU 时间之和"而不是墙钟：并行时设置这个标志，
    /// <see cref="Report"/> 会多打一行说明，避免把 `share` 当成墙钟占比读（并行下它会超过 100%）。
    /// </summary>
    public static bool SummedAcrossThreads { get; set; }

    /// <summary>取一个时间戳；未启用时返回 0（<see cref="Since"/> 会因此什么都不做）。</summary>
    public static long Stamp() => On ? Stopwatch.GetTimestamp() : 0L;

    /// <summary>从 <paramref name="stamp"/> 累计到 key 上。</summary>
    public static void Since(string key, long stamp)
    {
        if (!On || stamp == 0L)
            return;
        var delta = Stopwatch.GetTimestamp() - stamp;
        lock (Gate)
        {
            Ticks[key] = Ticks.GetValueOrDefault(key) + delta;
            Hits[key] = Hits.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>直接累加一段时长（供已经自己掐表的调用方用）。</summary>
    public static void Add(string key, long ticks)
    {
        if (!On || ticks <= 0L)
            return;
        lock (Gate)
        {
            Ticks[key] = Ticks.GetValueOrDefault(key) + ticks;
            Hits[key] = Hits.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>记一个整数读数（步数、求值次数、GC 次数之类的"次数"而不是"时长"）。</summary>
    public static void Count(string key, long value)
    {
        if (!On)
            return;
        lock (Gate)
            Counters[key] = Counters.GetValueOrDefault(key) + value;
    }

    /// <summary>把累计表按耗时降序打出来（含占总墙钟的百分比）。</summary>
    /// <param name="writer">输出目标。</param>
    /// <param name="overallStamp">整轮开始的时间戳。</param>
    public static void Report(TextWriter writer, long overallStamp)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!On)
            return;

        var overall = overallStamp == 0L ? 0L : Stopwatch.GetTimestamp() - overallStamp;
        var overallMs = ToMs(overall);
        writer.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"perf wall={overallMs:0.0}ms gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)} "
            + $"allocBytes={GC.GetTotalAllocatedBytes(precise: false)} "
            + $"gcPauseMs={GC.GetTotalPauseDuration().TotalMilliseconds:0.0}"));
        // 并行时阶段表是"各副本 CPU 之和"，占比的分母仍是墙钟：这一行是给读表的人看的，不参与任何判定。
        if (SummedAcrossThreads)
            writer.WriteLine("perf note=phases are CPU time summed over replica threads; share is vs wall and may exceed 100%");
        foreach (var (key, value) in Ticks.OrderByDescending(pair => pair.Value))
        {
            var ms = ToMs(value);
            var share = overallMs > 0d ? ms / overallMs * 100d : 0d;
            writer.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"perf phase={key} ms={ms:0.0} share={share:0.00}% n={Hits.GetValueOrDefault(key)}"));
        }

        foreach (var (key, value) in Counters.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"perf count={key} value={value}"));
    }

    // 计时器标称频率 → 毫秒。
    private static double ToMs(long ticks) => ticks * 1_000d / Stopwatch.Frequency;
}
