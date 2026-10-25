namespace AEAssist4.Framework.Log;

// 日志限流门控：把"每帧都可能发生的事"压成"状态变了 + 固定节奏各一条"。
//
// 为什么需要它：主日志的 async sink 缓冲区满了之后是**静默丢行**，不是报错。也就是说
// 一个每帧打日志的调用点不会把日志打爆，而是会把日志**删掉**——包括本来能定位问题的那几行。
// 限流在这里是正确性要求，不是整洁要求。
//
// 用之前先记住三条：
//
// 1. **只准在框架线程上用。** 这几个 struct 是无同步的读改写；跨线程用会漏放行或丢计数。
//    （`CoreLogger` 自己是线程安全的，那是另一回事——它的 sink 字段是 volatile。）
// 2. **状态必须放在被插桩对象的实例字段里。** 不要做成静态的：`CombatScheduler` 在生产、
//    几十处测试和 11 个 benchmark profile 里都是裸构造的，进程级状态会在它们之间串味，
//    而 benchmark 的分配数字会因此变得不确定。
// 3. **时间一律由调用方传进来**，门控自己绝不取时钟——AEAS0008 禁止 `Stopwatch`/`DateTime`/
//    `Environment.TickCount64`，而且调度链上只有一个时间来源：帧的时间戳。
//
// 两个最容易犯的错：
//
//   // 错：字段被拷贝一份，状态更新丢了，门控永远停在初始态（等于没限流）
//   var gate = _myGate;
//   if (gate.ShouldLog(...)) ...
//
//   // 错：key 是插值出来的新字符串，每次都不相等 => "变化才记"退化成"每次都记"
//   _gate.ShouldLog($"key-{id}", ...)
//
// 正确姿势是直接对字段调，key 传已经存在的稳定字符串（`ActionKey.Value`、`registration.Key`）：
//
//   if (_myGate.ShouldLog(value, nowMs, reEmitMs, out var suppressed)) CoreLogger.Info($"... (+{suppressed})");

// 值变了就放行；值没变则只在距上次放行 ≥ reEmitMs 时再放行一次。
// 重发窗口是给"卡住不动的状态"留的：一直不出技能时，你要能看见它已经卡了多久，而不是只有一行。
//
// **`reEmitMs <= 0` 的含义是"只在变化时放行、从不重发"**，不是"不抑制"——
// 想不受限就压根别用门控。现有调用点都传正的毫秒数，别传 0。
public struct LogChangeGate
{
    private long _lastEmitMs;
    private int _lastValue;
    private bool _armed;
    private int _suppressed;

    /// <param name="suppressed">本次放行之前被压掉的次数（0 表示没有积压）。不放行时无意义。</param>
    public bool ShouldLog(int value, long nowMs, int reEmitMs, out int suppressed)
    {
        if (_armed && value == _lastValue && (reEmitMs <= 0 || nowMs - _lastEmitMs < reEmitMs))
        {
            _suppressed++;
            suppressed = 0;
            return false;
        }

        suppressed = _suppressed;
        _armed = true;
        _lastValue = value;
        _lastEmitMs = nowMs;
        _suppressed = 0;
        return true;
    }

    public void Reset()
    {
        _armed = false;
        _lastValue = 0;
        _lastEmitMs = 0;
        _suppressed = 0;
    }
}

// 同上，但按稳定字符串 key 判"变没变"。key 必须是**已存在**的字符串——传插值结果等于每次都变。
public struct LogKeyChangeGate
{
    private string? _lastKey;
    private long _lastEmitMs;
    private int _suppressed;

    /// <param name="suppressed">本次放行之前被压掉的次数。</param>
    public bool ShouldLog(string key, long nowMs, int reEmitMs, out int suppressed)
    {
        if (_lastKey is not null
            && string.Equals(_lastKey, key, StringComparison.Ordinal)
            && (reEmitMs <= 0 || nowMs - _lastEmitMs < reEmitMs))
        {
            _suppressed++;
            suppressed = 0;
            return false;
        }

        suppressed = _suppressed;
        _lastKey = key;
        _lastEmitMs = nowMs;
        _suppressed = 0;
        return true;
    }

    public void Reset()
    {
        _lastKey = null;
        _lastEmitMs = 0;
        _suppressed = 0;
    }
}

// 固定节奏放行：首次立刻，之后每 periodMs 一次。
// 下一拍从本次 nowMs 起算而不是从上一起算——卡顿之后才不会把错过的几拍一口气补发出来。
public struct LogPeriodicGate
{
    private long _nextMs;
    private bool _armed;

    public bool ShouldLog(long nowMs, int periodMs)
    {
        if (_armed && nowMs < _nextMs)
            return false;

        _armed = true;
        _nextMs = nowMs + periodMs;
        return true;
    }

    public void Reset()
    {
        _armed = false;
        _nextMs = 0;
    }
}

// 每个 key 各自按固定节奏放行：同一个 key 距上次放行 < periodMs 时压掉，不同 key 之间互不影响。
//
// 为什么需要它（`LogChangeGate` / `LogKeyChangeGate` 做不到）：那两个都只有**一格**状态，
// 而"变化"是按帧逐次判的。两个不同的 key 逐帧交替（一帧里 resolver 记一条、plan 记一条，
// 下一帧再来一遍）时，"变了"每一帧都成立，于是每帧放行两条——正是文件头最后一条警告的那个弱点。
// `ACR diag:` 的 Debug 镜像面对的就是这种多键交替的流量：真机实测一个"没目标"的状态下
// 那条镜像 ~104 行/秒，而它只是同一个诊断在重复。
//
// **键空间没有上界**（调用方可能拿整行哈希当 key，而 `Submitted:{epoch}:{sequence}` 每条都不同），
// 所以不能像 `LogOnceSet` 那样用哈希集合记账：这张表是固定容量的，满了挤掉**最久没放行**的那一格。
// 被挤掉的 key 会因此多放行一条——对日志无害；而不设容量上限的字典会随运行时长无界增长。
//
// 格子少是刻意的：它只挡"少数几个键反复出现"的刷屏，装不下的那些本来就该照实报出来。
// 注意它的状态活在数组里，所以把字段拷一份并不会像别的门控那样"停止更新"（数组是共享的）——
// 但仍旧别拷贝：两个 SchedulerDiagnostics 共用一张表只会让限流更松。
public struct LogKeyPeriodicGate
{
    private const int SlotCount = 8;

    private Entry[]? _entries;
    private int _count;

    /// <summary>一格 state：这个 key 上一次被放行的时刻。</summary>
    private struct Entry
    {
        public int Key;
        public long LastEmitMs;
    }

    public bool ShouldLog(int key, long nowMs, int periodMs)
    {
        var entries = _entries ??= new Entry[SlotCount];
        var oldest = 0;
        for (var index = 0; index < _count; index++)
        {
            if (entries[index].Key == key)
            {
                if (nowMs - entries[index].LastEmitMs < periodMs)
                    return false;
                entries[index].LastEmitMs = nowMs;
                return true;
            }

            if (entries[index].LastEmitMs < entries[oldest].LastEmitMs)
                oldest = index;
        }

        // 表没满就往后追加，满了就挤掉最久没放行的那一格。
        if (_count < SlotCount)
            oldest = _count++;
        entries[oldest].Key = key;
        entries[oldest].LastEmitMs = nowMs;
        return true;
    }

    public void Reset()
    {
        _entries = null;
        _count = 0;
    }
}

// 每个 key 只放行一次。用于"第一次见到就够"的东西：跳帧原因、异常类型、被丢弃的派发。
//
// 键空间必须**有界**——调用方负责保证。今天的键要么来自有限枚举（异常类型名），
// 要么来自有容量上限的声明表（resolver/plan/command，见 `RotationManager` 的容量常量）；
// 没有一个是"每帧一个新值"。键无界就等于无界内存。
// 本文件会分配的只有两个 gate：这里的 `HashSet` 与 `LogKeyPeriodicGate` 的槽表，
// 而且都只在**首次放行路径**上分配：`Add` 一个已存在的 key 不分配。
//
// **key 是 int 而不是 string，这是刻意的**：string key 会诱使调用方写成
// `ShouldLog($"{a}|{b}")` 或 `ShouldLog(someEnum.ToString())`——前者每次调用都拼一个新字符串，
// 后者每次调用都**装箱一个枚举**。而 C# 的参数是**先求值再进方法**的，所以哪怕这次门控不放行，
// 那份分配也已经发生了：热路径上每帧白扔 24 字节，而且从代码上完全看不出来。
// 传哈希/整数就把这类开销从"看不出来"变成"写不出来"。
// 哈希碰撞只会让两条不同的消息共用一次放行额度，对日志无害。
public struct LogOnceSet
{
    private HashSet<int>? _seen;

    public bool ShouldLog(int key)
    {
        _seen ??= [];
        return _seen.Add(key);
    }

    public void Reset() => _seen?.Clear();
}
