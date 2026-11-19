using System.Runtime.ExceptionServices;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 副本级并行：按副本下标派发，结果按原下标落位。
/// <para>
/// 存在的理由只有一个——<c>eval scenario</c> 的墙钟几乎全在副本里，而副本之间没有任何共享状态
/// （每副本一份世界、一份宿主、一份审计），所以并行只改"谁先跑"，不改"跑出什么"。
/// 结果按下标写回是这条保证的落点：汇总、审计累加、控制台打印都还在原顺序上做，
/// 于是 <c>--threads=1</c> 与 <c>--threads=N</c> 的报告逐位相同。
/// </para>
/// <para>
/// 默认值是逻辑核数：这个命令是离线的，不抢任何实时线程。
/// </para>
/// </summary>
internal static class ReplicaReplay
{
    /// <summary>默认并行度（逻辑核数）。</summary>
    public static int DefaultThreads => Environment.ProcessorCount;

    /// <summary>
    /// 跑 <paramref name="count"/> 个副本并返回结果数组（下标 = 副本下标）。
    /// <paramref name="threads"/> ≤ 1 时逐副本串行——那是改造前的时序，用来对拍。
    /// 副本体抛异常时把原始异常原样抛出（不是 <see cref="AggregateException"/>），
    /// 否则上层的 <c>catch (ArgumentException)</c> 会漏掉它、退出码从 2 变成 1。
    /// </summary>
    public static T[] Run<T>(int count, int threads, Func<int, T> body)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentNullException.ThrowIfNull(body);

        var results = new T[count];
        if (count == 0)
            return results;
        if (threads <= 1 || count == 1)
        {
            for (var index = 0; index < count; index++)
                results[index] = body(index);
            return results;
        }

        try
        {
            Parallel.For(
                0,
                count,
                new ParallelOptions { MaxDegreeOfParallelism = threads },
                index => results[index] = body(index));
        }
        catch (AggregateException aggregate)
        {
            ExceptionDispatchInfo.Capture(aggregate.InnerExceptions[0]).Throw();
        }

        return results;
    }

    /// <summary>
    /// 解析并行度：正整数，1 = 串行（改造前时序）。
    /// 0 与负数不是"自动"，是写错了——静默退回默认值会让"这一轮用了几个线程"从读数里消失。
    /// </summary>
    public static int Parse(string text)
    {
        if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var threads) || threads <= 0)
            throw new ArgumentException($"--threads expects a positive integer, got '{text}'.");

        return threads;
    }
}
