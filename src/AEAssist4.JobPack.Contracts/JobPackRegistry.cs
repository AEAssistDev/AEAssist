using System.Diagnostics.CodeAnalysis;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 职业包注册表：宿主启动时注册全部包，之后只从两把键查询。
// 同一职业/同一种量谱只保留最后一次注册（测试里 Clear 后重新注册是常态）。
// 豁免 AEAS0011：注册发生在启动与测试重置，测试宿主会并行跑多个 collection 并发 Register/Clear，
// 锁保证两张表成对切换；读侧仍只在框架线程（Justification 只用 ASCII，AEAS0001 禁中文字面量）。
[SuppressMessage("AEAssist4", "AEAS0011",
    Justification = "Register/Clear run at startup and in parallel test collections; the gate keeps both maps switching together.")]
public static class JobPackRegistry
{
    private static readonly object Gate = new();
    private static readonly Dictionary<JobId, IJobPack> ByJob = [];
    private static readonly Dictionary<JobGaugeKind, IJobPack> ByGauge = [];

    /// <summary>注册一个包；同一职业与量谱的旧包被替换。</summary>
    public static void Register(IJobPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        lock (Gate)
        {
            ByJob[pack.Job] = pack;
            ByGauge[pack.GaugeKind] = pack;
        }
    }

    /// <summary>按职业查包；没注册返回 null。</summary>
    public static IJobPack? For(JobId job)
    {
        lock (Gate)
        {
            return ByJob.TryGetValue(job, out var pack) ? pack : null;
        }
    }

    /// <summary>按量谱种类查包；没注册返回 null。</summary>
    public static IJobPack? ForGauge(JobGaugeKind kind)
    {
        lock (Gate)
        {
            return ByGauge.TryGetValue(kind, out var pack) ? pack : null;
        }
    }

    /// <summary>清空注册表；仅供测试在用例之间重置。</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            ByJob.Clear();
            ByGauge.Clear();
        }
    }
}
